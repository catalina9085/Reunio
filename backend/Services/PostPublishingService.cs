using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Integrations.Storage;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services.Analysis;
using Reunio.Api.Services.Interfaces;
using Reunio.Api.Services.Validation;

namespace Reunio.Api.Services;

/// <summary>
/// Publishing and its failure model
/// ------------------------------
/// The AI analysis is OPTIONAL. The Post, its photos and its notifications are always built from the form and
/// photos in THIS request (validated again here); the ticket is never a source of post data. The ticket is only
/// evidence that a given form + photos were analyzed, and it is used for exactly one thing: the validated
/// candidates inside it may produce notifications, but only when it describes exactly what is being published.
///
/// Blob Storage and SQL can't share a transaction, so the order and the recovery rules matter:
///
///  1. If a post with the request's PublishId already exists, return it (retry / double tap / lost response).
///     This runs first and needs nothing else from the request.
///  2. Validate the form and photos of the request. Each photo is sanitized once and fingerprinted
///     (type, size, SHA-256 of the sanitized bytes).
///  3. Decide whether the analysis can be used: the ticket must pass every check of the ticket service
///     (signature, expiry, owner, staging folder) AND describe exactly this form and these photos.
///     Anything else (no ticket, bad ticket, edited data) simply means "no candidates": publishing goes on.
///  4. Upload the sanitized photos straight to their final blob names posts/{postId}/{n}.ext. The names are deterministic
///     and uploads overwrite, so repeating it is harmless. A failure here aborts before anything exists in SQL.
///  5. In ONE SQL transaction: insert the Post (Id = PublishId) and its PostImage rows; then, only if step 3
///     accepted the analysis, CLAIM the ticket (insert an AnalysisTicketClaim keyed by the analysis id) and only
///     after the claim succeeded insert the notifications. A ticket can be claimed by one post only: if the claim
///     is lost the attempt is rolled back and repeated without the analysis (the post is still published, with
///     no notifications). Two concurrent requests with the same PublishId collide on the Post primary key; the
///     loser is rolled back completely, its tracker is cleared, and it then reads the winner's post.
///     The response's AnalysisApplied is true only when this post owns a claim, so a retry reports the original value.
///  6. After commit, delete the staged analysis photos best effort (the drafts/ lifecycle rule is the backstop).
///
/// If SQL fails after step 4, the uploaded blobs are deliberately NOT deleted: a concurrent request
/// with the same PublishId may be about to reference them. They are overwritten by a retry, and blobs
/// under posts/ whose post doesn't exist are removed by an orphan sweep (not implemented yet).
/// </summary>
public sealed class PostPublishingService(
    ReunioDbContext db,
    IBlobStorageService blobs,
    IAnalysisTicketService tickets,
    IOptions<MatchingOptions> matchingOptions,
    IOptions<StorageOptions> storageOptions,
    TimeProvider time,
    ILogger<PostPublishingService> logger) : IPostPublishingService
{
    public async Task<PublishPostResponseDto> PublishAsync(
        Guid userId,
        PublishPostRequestDto request,
        IReadOnlyList<IFormFile> photos,
        CancellationToken cancellationToken)
    {
        var postId = request.PublishId ?? throw new BadRequestException("The publish id is required.");
        if (postId == Guid.Empty)
        {
            throw new BadRequestException("The publish id is not valid.");
        }

        // 1. Replay: the same publish attempt was already completed (or a different user owns this id: 409).
        var existing = await FindPublishedAsync(postId, userId, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var now = time.GetUtcNow();

        // 2. The post is built from this request, so this request must be valid on its own.
        var form = PostFormData.From(request);
        var errors = PostFormRules.Validate(form, now).Select(violation => violation.Message).ToList();
        var inspection = await PhotoRules.InspectAsync(photos, storageOptions.Value, cancellationToken);
        errors.AddRange(inspection.Errors);

        if (errors.Count > 0)
        {
            throw new BadRequestException(string.Join(" ", errors));
        }

        // 3. May the analysis be used? Never an error: at worst it is ignored.
        // The ticket stores fingerprints of the sanitized bytes, so this request is sanitized the same way.
        var fingerprints = inspection.Photos.Select(photo => photo.Fingerprint).ToList();
        var analysis = EvaluateAnalysis(request.Ticket, userId, form, fingerprints);

        try
        {
            await UploadPhotosAsync(postId, inspection.Photos, cancellationToken);

            // Only a session that passed every check AND describes exactly this report may even try to claim the
            // ticket; the claim itself (inside the transaction) decides whether it is really used.
            var sessionToClaim = analysis.Outcome == AnalysisOutcome.Applied ? analysis.Session : null;

            var response = await PersistAsync(
                postId, userId, form, fingerprints, sessionToClaim, analysis.Outcome, now, cancellationToken);

            if (analysis.Session is not null)
            {
                await DiscardStagedPhotosAsync(analysis.Session);
            }

            return response;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A concurrent request with the same PublishId may have succeeded. If the post exists,
            // this request's outcome is "published".
            var published = await TryFindPublishedAsync(postId, userId);
            if (published is not null)
            {
                logger.LogInformation("Publish was completed by a concurrent request; returning the existing post.");
                return published;
            }

            throw;
        }
    }

    /// <summary>
    /// Decides whether the ticket's candidates may be used. The candidates are only ever read from the ticket
    /// (never from the request), and only when the ticket was accepted by the ticket service (signature, expiry,
    /// owner, staging folder) and describes EXACTLY the form and photos being published.
    /// </summary>
    private AnalysisCheck EvaluateAnalysis(
        string? ticket, Guid userId, PostFormData form, IReadOnlyList<PhotoFingerprint> photos)
    {
        if (string.IsNullOrWhiteSpace(ticket))
        {
            return new AnalysisCheck(AnalysisOutcome.NotProvided, null);
        }

        if (!tickets.TryRead(ticket, userId, out var session) || session is null)
        {
            return new AnalysisCheck(AnalysisOutcome.Unusable, null);
        }

        // Keep the session even when it doesn't match: its staged photos still belong to this user and can be cleaned up.
        return session.DescribesExactly(form, photos)
            ? new AnalysisCheck(AnalysisOutcome.Applied, session)
            : new AnalysisCheck(AnalysisOutcome.Mismatch, session);
    }

    private async Task UploadPhotosAsync(
        Guid postId,
        IReadOnlyList<PreparedPhoto> photos,
        CancellationToken cancellationToken)
    {
        for (var index = 0; index < photos.Count; index++)
        {
            try
            {
                var photo = photos[index];
                await using var stream = new MemoryStream(photo.Bytes, writable: false);
                await blobs.UploadAsync(
                    BlobContainerKind.PostImages,
                    FinalBlobName(postId, photo.ContentType, index),
                    stream,
                    photo.ContentType,
                    cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new DependencyFailureException("The photos could not be saved. Please try again.", exception);
            }
        }
    }

    /// <summary>
    /// Saves the post (and, when the analysis may be used, claims the ticket and creates the notifications) in
    /// one transaction. "Claiming" the ticket = inserting an AnalysisTicketClaim whose primary key is the
    /// analysis id: only one transaction in the whole system can ever commit that row.
    ///
    /// If the claim is lost (another publication already used this ticket) nothing of this attempt is kept and
    /// the publication is simply repeated WITHOUT the analysis. Losing a claim never fails a publish.
    /// </summary>
    private Task<PublishPostResponseDto> PersistAsync(
        Guid postId,
        Guid userId,
        PostFormData form,
        IReadOnlyList<PhotoFingerprint> photos,
        AnalysisSession? sessionToClaim,
        AnalysisOutcome outcome,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // The execution strategy re-runs the whole delegate on transient SQL errors, so it must be
        // self-contained: each attempt starts from a clean change tracker and opens its own transaction.
        var strategy = db.Database.CreateExecutionStrategy();

        return strategy.ExecuteAsync(async () =>
        {
            var result = await TryPersistAsync(
                postId, userId, form, photos, sessionToClaim, outcome, now, cancellationToken);

            if (result.ClaimLost)
            {
                logger.LogInformation("The analysis ticket was already used by another publication; publishing without it.");
                result = await TryPersistAsync(
                    postId, userId, form, photos, null, AnalysisOutcome.AlreadyUsed, now, cancellationToken);
            }

            return result.Response!;
        });
    }

    private async Task<PersistResult> TryPersistAsync(
        Guid postId,
        Guid userId,
        PostFormData form,
        IReadOnlyList<PhotoFingerprint> photos,
        AnalysisSession? sessionToClaim,
        AnalysisOutcome outcome,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var post = BuildPost(postId, userId, form, photos, now);
            db.Posts.Add(post);

            // The post first: a PRIMARY KEY collision here means the same PublishId is being published
            // concurrently (handled below). The claim row references this post, so it must come second.
            await db.SaveChangesAsync(cancellationToken);

            var notifications = new List<Notification>();
            var applied = false;

            if (sessionToClaim is not null)
            {
                db.AnalysisTicketClaims.Add(new AnalysisTicketClaim
                {
                    AnalysisId = sessionToClaim.AnalysisId,
                    PostId = postId,
                    ClaimedAt = now,
                    ExpiresAt = sessionToClaim.ExpiresAt,
                });

                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException exception) when (exception.IsUniqueConstraintViolation())
                {
                    // Another publication holds (or just committed) the claim for this analysis id. If it was still
                    // uncommitted, this insert waited for it, so the answer is final. Drop this whole attempt.
                    await transaction.RollbackAsync(CancellationToken.None);
                    db.ChangeTracker.Clear();
                    return PersistResult.Lost;
                }

                // The ticket is ours: only now are the (database re-validated) candidates allowed to notify.
                applied = true;
                notifications = await BuildNotificationsAsync(
                    postId, userId, form, sessionToClaim.Candidates, now, cancellationToken);
                db.Notifications.AddRange(notifications);
                await db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            logger.LogInformation(
                "Published a {Type} post with {PhotoCount} photo(s) and {NotificationCount} notification(s). Analysis: {Analysis}.",
                post.Type, post.Images.Count, notifications.Count, applied ? AnalysisOutcome.Applied : outcome);

            return PersistResult.Done(ToResponse(post.Id, post.Type, post.Status, post.CreatedAt, applied));
        }
        catch (DbUpdateException exception) when (exception.IsUniqueConstraintViolation())
        {
            // Same PublishId published concurrently: the other transaction won. Discard everything this
            // attempt did (nothing was committed), then report the winner's post.
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();

            var existing = await FindPublishedAsync(postId, userId, cancellationToken);
            if (existing is not null)
            {
                return PersistResult.Done(existing);
            }

            throw;
        }
    }

    private Post BuildPost(
        Guid postId, Guid userId, PostFormData form, IReadOnlyList<PhotoFingerprint> photos, DateTimeOffset now)
    {
        return new Post
        {
            // Server-validated values only. The id is the client's PublishId: a second insert can't succeed.
            Id = postId,
            AuthorId = userId,
            Type = form.Type,
            Species = form.Species,
            AnimalName = form.Type == PostType.Lost ? form.AnimalName : null,
            Breed = form.Breed,
            IdentifyingDetails = form.IdentifyingDetails,
            Description = form.Description,
            Latitude = form.Latitude,
            Longitude = form.Longitude,
            LocationDescription = form.LocationDescription,
            IsLocationApproximate = form.IsLocationApproximate,
            IncidentAt = form.IncidentAt,
            Status = PostStatus.Active,
            CreatedAt = now,
            UpdatedAt = now,
            Images = photos
                .Select((photo, index) => new PostImage
                {
                    PostId = postId,
                    BlobName = FinalBlobName(postId, photo.ContentType, index),
                    ContentType = photo.ContentType,
                    SortOrder = index,
                })
                .ToList(),
        };
    }

    /// <summary>
    /// Re-validates the candidates against the database and creates at most MaxNotificationsPerPost
    /// possible-match notifications. Anything invalid is skipped silently. With no candidates (no analysis,
    /// a rejected analysis or no matches) nothing is queried and nothing is created.
    /// </summary>
    private async Task<List<Notification>> BuildNotificationsAsync(
        Guid postId,
        Guid userId,
        PostFormData form,
        IReadOnlyList<AnalysisCandidate> candidates,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var matching = matchingOptions.Value;

        // Distinct ids with their best score; the scores come from the signed ticket.
        var scores = candidates
            .Where(candidate => double.IsFinite(candidate.Score))
            .GroupBy(candidate => candidate.PostId)
            .ToDictionary(group => group.Key, group => group.Max(candidate => candidate.Score));

        if (scores.Count == 0)
        {
            return new List<Notification>();
        }

        var ids = scores.Keys.ToList();
        var opposite = PostFormRules.Opposite(form.Type);

        var rows = await db.Posts
            .AsNoTracking()
            .Where(post => ids.Contains(post.Id)
                           && post.Status == PostStatus.Active
                           && post.Type == opposite
                           && post.AuthorId != userId
                           && post.Author.DeletedAt == null
                           && post.Author.NotifyPossibleMatches)
            .Select(post => new { post.Id, post.AuthorId, post.Species, post.Latitude, post.Longitude })
            .ToListAsync(cancellationToken);

        var eligible = rows
            .Where(row => scores[row.Id] >= matching.MinNotificationScore
                          && PostFormRules.AreSpeciesCompatible(form.Species, row.Species)
                          && GeoMath.HaversineKm(form.Latitude, form.Longitude, row.Latitude, row.Longitude)
                              <= matching.CandidateRadiusKm)
            .OrderByDescending(row => scores[row.Id])
            .ThenBy(row => row.Id)
            .Take(matching.MaxNotificationsPerPost)
            .ToList();

        // Counts only: no ids, names or locations in the logs.
        logger.LogInformation(
            "Match validation: {Requested} candidate(s) in the ticket, {Found} still eligible in the database, {Notified} notified.",
            ids.Count, rows.Count, eligible.Count);

        return eligible.Select(row => new Notification
        {
            RecipientId = row.AuthorId,
            Type = NotificationType.PossibleMatch,
            PostId = postId,
            RelatedPostId = row.Id,
            CreatedAt = now,
        }).ToList();
    }

    private async Task DiscardStagedPhotosAsync(AnalysisSession session)
    {
        foreach (var photo in session.Photos)
        {
            try
            {
                await blobs.DeleteAsync(BlobContainerKind.PostImages, photo.BlobName, CancellationToken.None);
            }
            catch (Exception exception)
            {
                // Not fatal: the post is already published and the drafts/ lifecycle rule removes leftovers.
                logger.LogWarning(exception, "Could not delete a staged photo after publishing.");
            }
        }
    }

    private async Task<PublishPostResponseDto?> FindPublishedAsync(
        Guid postId, Guid userId, CancellationToken cancellationToken)
    {
        var row = await db.Posts
            .AsNoTracking()
            .Where(post => post.Id == postId)
            .Select(post => new
            {
                post.AuthorId,
                post.Type,
                post.Status,
                post.CreatedAt,
                // The claim is written in the same transaction as the post, so it is the permanent record of
                // "this post was published with its analysis applied". A retry reports exactly that.
                AnalysisApplied = db.AnalysisTicketClaims.Any(claim => claim.PostId == post.Id),
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        if (row.AuthorId != userId)
        {
            throw new ConflictException("This post can't be published.");
        }

        return ToResponse(postId, row.Type, row.Status, row.CreatedAt, row.AnalysisApplied);
    }

    /// <summary>Like FindPublishedAsync, but never throws (used while recovering from another failure).</summary>
    private async Task<PublishPostResponseDto?> TryFindPublishedAsync(Guid postId, Guid userId)
    {
        try
        {
            return await FindPublishedAsync(postId, userId, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Could not check whether the post was already published.");
            return null;
        }
    }

    private string FinalBlobName(Guid postId, string contentType, int sortOrder) =>
        $"{storageOptions.Value.PostsPrefix}{postId:N}/{sortOrder}{PhotoRules.ExtensionFor(contentType)}";

    private static PublishPostResponseDto ToResponse(
        Guid postId, PostType type, PostStatus status, DateTimeOffset createdAt, bool analysisApplied) => new()
    {
        PostId = postId,
        Type = type,
        Status = status,
        CreatedAt = createdAt,
        AnalysisApplied = analysisApplied,
    };

    /// <summary>What happened to the ticket (logged; never sent to the client).</summary>
    private enum AnalysisOutcome
    {
        /// <summary>No ticket was sent: normal publish, no matching notifications.</summary>
        NotProvided,

        /// <summary>The ticket failed a security check (tampered, malformed, expired, someone else's...): ignored.</summary>
        Unusable,

        /// <summary>A genuine ticket, but the form or photos changed since the analysis: its candidates are stale, ignored.</summary>
        Mismatch,

        /// <summary>A genuine ticket that describes exactly this report: its validated candidates may notify.</summary>
        Applied,

        /// <summary>A genuine, matching ticket, but another publication claimed it first: ignored.</summary>
        AlreadyUsed,
    }

    /// <summary>Result of one persist attempt: the response, or "the ticket claim was lost" (nothing was saved).</summary>
    private sealed record PersistResult(PublishPostResponseDto? Response, bool ClaimLost)
    {
        public static readonly PersistResult Lost = new(null, true);

        public static PersistResult Done(PublishPostResponseDto response) => new(response, false);
    }

    private sealed record AnalysisCheck(AnalysisOutcome Outcome, AnalysisSession? Session);
}
