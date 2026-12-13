using Microsoft.EntityFrameworkCore;
using Reunio.Api.Common;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services.Analysis;
using Reunio.Api.Services.Interfaces;
using Reunio.Api.Services.Mapping;
using Reunio.Api.Services.Validation;

namespace Reunio.Api.Services;

/// <summary>
/// Reading, editing, resolving, bookmarking and reporting posts. Publishing lives in <see cref="PostPublishingService"/>.
///
/// Rules this service enforces (the controller only forwards):
///  - Lists are keyset-paged and read-only (AsNoTracking). Feed and "mine" page on (CreatedAt, Id) newest first, the
///    saved list on (SavedAt, PostId) newest first; the next page is "strictly before the cursor". Each page is two
///    queries (posts + their author + only the main image, then which of them the viewer bookmarked): no N+1.
///  - Only ACTIVE posts are in the feed. Details, "mine" and "saved" also show RESOLVED posts: a resolved post stays
///    reachable (notifications, bookmarks, the author's history), it just leaves the feed, the map and matching.
///    There is no private post, so "not found" is the only way a details request fails.
///  - Only the author edits or resolves a post (ForbiddenException otherwise); the viewer is always the authenticated
///    user passed in, never something taken from a request body.
///  - Resolving, saving and reporting are idempotent. Nothing here deletes a post; the only row ever removed is a
///    user's own bookmark.
///  - Resolving does not create a notification. A report update is a change to the recipient's own report, and the
///    only person who can resolve a post is its author, so the only candidate recipient is the actor. A user is
///    never notified about their own action. A bookmark, a comment or a possible match does not make someone a
///    recipient of this event.
/// </summary>
public sealed class PostService(
    ReunioDbContext db,
    PostMapper mapper,
    TimeProvider time,
    ILogger<PostService> logger) : IPostService
{
    // The same limits as the [Range] / [StringLength] attributes of the request DTOs. Model validation rejects bad
    // HTTP requests first; they are repeated here because the service is also called directly.
    private const int MinLimit = 1;
    private const int MaxLimit = 50;
    private const int MaxSearchLength = 100;

    // ---------- Lists ----------

    public async Task<CursorPageDto<PostSummaryDto>> GetFeedAsync(
        Guid userId, PostFeedQueryDto query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (limit, cursor) = ReadPaging(query);
        ValidateFeedFilters(query);

        var posts = db.Posts.AsNoTracking().Where(post => post.Status == PostStatus.Active);

        if (query.Type is { } type)
        {
            posts = posts.Where(post => post.Type == type);
        }

        if (query.Species is { } species)
        {
            posts = posts.Where(post => post.Species == species);
        }

        if (query.Period is { } period)
        {
            // Rolling window on when the animal was lost or found (what the mobile filter does today), not on
            // when the post was published, and not on a calendar day (which would depend on the user's time zone).
            var since = time.GetUtcNow() - PeriodLength(period);
            posts = posts.Where(post => post.IncidentAt >= since);
        }

        if (Normalize(query.Location) is { } location)
        {
            var pattern = ContainsPattern(location);
            posts = posts.Where(post => EF.Functions.Like(post.LocationDescription, pattern, EscapeCharacter));
        }

        if (Normalize(query.Search) is { } search)
        {
            var pattern = ContainsPattern(search);
            // The species is stored as its name, so the species whose name contains the text are matched by value.
            var matchingSpecies = Enum.GetValues<AnimalSpecies>()
                .Where(value => value.ToString().Contains(search, StringComparison.OrdinalIgnoreCase))
                .ToList();

            posts = posts.Where(post =>
                EF.Functions.Like(post.AnimalName, pattern, EscapeCharacter)
                || EF.Functions.Like(post.Breed, pattern, EscapeCharacter)
                || EF.Functions.Like(post.Description, pattern, EscapeCharacter)
                || EF.Functions.Like(post.LocationDescription, pattern, EscapeCharacter)
                || matchingSpecies.Contains(post.Species));
        }

        return await ReadNewestFirstPageAsync(userId, posts, cursor, limit, cancellationToken);
    }

    public async Task<CursorPageDto<PostSummaryDto>> GetMyPostsAsync(
        Guid userId, CursorQueryDto paging, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paging);
        var (limit, cursor) = ReadPaging(paging);

        var posts = db.Posts.AsNoTracking().Where(post => post.AuthorId == userId);
        return await ReadNewestFirstPageAsync(userId, posts, cursor, limit, cancellationToken);
    }

    public async Task<CursorPageDto<PostSummaryDto>> GetSavedPostsAsync(
        Guid userId, CursorQueryDto paging, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paging);
        var (limit, cursor) = ReadPaging(paging);

        var bookmarks = db.SavedPosts.AsNoTracking().Where(saved => saved.UserId == userId);

        if (cursor is { } position)
        {
            var (savedAt, postId) = (position.Timestamp, position.Id);
            bookmarks = bookmarks.Where(saved =>
                saved.SavedAt < savedAt || (saved.SavedAt == savedAt && saved.PostId.CompareTo(postId) < 0));
        }

        var rows = await bookmarks
            .OrderByDescending(saved => saved.SavedAt)
            .ThenByDescending(saved => saved.PostId)
            .Include(saved => saved.Post).ThenInclude(post => post.Author)
            .Include(saved => saved.Post).ThenInclude(post => post.Images.OrderBy(image => image.SortOrder).Take(1))
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var page = rows.Take(limit).ToList();

        return new CursorPageDto<PostSummaryDto>
        {
            // Every item of this list is, by definition, saved by the viewer.
            Items = page.Select(saved => mapper.ToSummary(saved.Post, userId, isSaved: true)).ToList(),
            NextCursor = rows.Count > limit
                ? new PageCursor(page[^1].SavedAt, page[^1].PostId).Encode()
                : null,
        };
    }

    // ---------- Single post ----------

    public async Task<PostDetailsDto> GetDetailsAsync(Guid userId, Guid postId, CancellationToken cancellationToken)
    {
        var post = await db.Posts
            .AsNoTracking()
            .Include(candidate => candidate.Author)
            .Include(candidate => candidate.Images)
            .FirstOrDefaultAsync(candidate => candidate.Id == postId, cancellationToken)
            ?? throw PostNotFound();

        return await BuildDetailsAsync(post, userId, cancellationToken);
    }

    public async Task<PostDetailsDto> UpdateAsync(
        Guid userId, Guid postId, UpdatePostRequestDto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Tracked: this is the one read that is followed by a write.
        var post = await db.Posts
            .Include(candidate => candidate.Author)
            .Include(candidate => candidate.Images)
            .FirstOrDefaultAsync(candidate => candidate.Id == postId, cancellationToken)
            ?? throw PostNotFound();

        // Ownership is checked before the content, so a stranger learns nothing from the validation messages.
        if (post.AuthorId != userId)
        {
            throw new ForbiddenException("Only the author can edit this post.");
        }

        var now = time.GetUtcNow();
        var form = ValidateUpdate(post.Type, request, now);

        // Type, status, photos and the author never change here. A Found post has no name (also a database CHECK).
        post.Species = form.Species;
        post.AnimalName = post.Type == PostType.Lost ? form.AnimalName : null;
        post.Breed = form.Breed;
        post.IdentifyingDetails = form.IdentifyingDetails;
        post.Description = form.Description;
        post.Latitude = form.Latitude;
        post.Longitude = form.Longitude;
        post.LocationDescription = form.LocationDescription;
        post.IsLocationApproximate = form.IsLocationApproximate;
        post.IncidentAt = form.IncidentAt;
        post.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken);

        return await BuildDetailsAsync(post, userId, cancellationToken);
    }

    public async Task ResolveAsync(Guid userId, Guid postId, CancellationToken cancellationToken)
    {
        var post = await db.Posts
            .AsNoTracking()
            .Where(candidate => candidate.Id == postId)
            .Select(candidate => new { candidate.AuthorId, candidate.Status })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw PostNotFound();

        if (post.AuthorId != userId)
        {
            throw new ForbiddenException("Only the author can resolve this post.");
        }

        if (post.Status == PostStatus.Resolved)
        {
            // Idempotent: a repeated tap or a retry after a lost response keeps the ORIGINAL ResolvedAt.
            return;
        }

        // No notification. The report's owner is the actor (see the class remarks), so there is nobody to tell.
        var now = time.GetUtcNow();

        // One conditional statement: if a concurrent request resolved it first, nothing matches and the first
        // ResolvedAt stays. Status and ResolvedAt change together (the database CHECK requires exactly that).
        var changed = await db.Posts
            .Where(candidate => candidate.Id == postId
                                && candidate.AuthorId == userId
                                && candidate.Status == PostStatus.Active)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(candidate => candidate.Status, PostStatus.Resolved)
                    .SetProperty(candidate => candidate.ResolvedAt, (DateTimeOffset?)now)
                    .SetProperty(candidate => candidate.UpdatedAt, now),
                cancellationToken);

        if (changed > 0)
        {
            logger.LogInformation("A post was resolved by its author. Post {PostId}.", postId);
        }
    }

    // ---------- Bookmarks ----------

    public async Task SaveAsync(Guid userId, Guid postId, CancellationToken cancellationToken)
    {
        // A resolved post can still be bookmarked (a bookmark never changes a post); a missing one cannot.
        await EnsurePostExistsAsync(postId, cancellationToken);

        var alreadySaved = await db.SavedPosts
            .AsNoTracking()
            .AnyAsync(saved => saved.UserId == userId && saved.PostId == postId, cancellationToken);

        if (alreadySaved)
        {
            return;
        }

        var bookmark = new SavedPost { UserId = userId, PostId = postId, SavedAt = time.GetUtcNow() };
        db.SavedPosts.Add(bookmark);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueConstraintViolation())
        {
            // The same bookmark was inserted concurrently: the outcome the caller wanted already holds.
            db.Entry(bookmark).State = EntityState.Detached;
        }
    }

    public async Task UnsaveAsync(Guid userId, Guid postId, CancellationToken cancellationToken)
    {
        await EnsurePostExistsAsync(postId, cancellationToken);

        // Scoped to the caller's own row: nobody can remove somebody else's bookmark. Removing a bookmark that
        // doesn't exist is fine (nothing matches).
        await db.SavedPosts
            .Where(saved => saved.UserId == userId && saved.PostId == postId)
            .ExecuteDeleteAsync(cancellationToken);
    }

    // ---------- Moderation ----------

    public async Task ReportAsync(
        Guid userId, Guid postId, ReportPostRequestDto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (reason, details) = ValidateReport(request);

        var post = await db.Posts
            .AsNoTracking()
            .Where(candidate => candidate.Id == postId)
            .Select(candidate => new { candidate.AuthorId })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw PostNotFound();

        if (post.AuthorId == userId)
        {
            throw new ForbiddenException("You can't report your own post.");
        }

        var alreadyReported = await db.PostReports
            .AsNoTracking()
            .AnyAsync(report => report.PostId == postId && report.ReporterId == userId, cancellationToken);

        if (alreadyReported)
        {
            // Idempotent: the first report stands (its reason and details are not overwritten).
            return;
        }

        var report = new PostReport
        {
            PostId = postId,
            ReporterId = userId, // always the authenticated user, never a value from the request
            Reason = reason,
            Details = details,
            CreatedAt = time.GetUtcNow(),
        };
        db.PostReports.Add(report);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueConstraintViolation())
        {
            db.Entry(report).State = EntityState.Detached;
            return;
        }

        // The reporter is deliberately not logged, and nothing about the report reaches any public DTO.
        logger.LogInformation("A post was reported. Post {PostId}, reason {Reason}.", postId, reason);
    }

    // ---------- Paging ----------

    private const string EscapeCharacter = "\\";

    /// <summary>
    /// The shared newest-first page: strictly before the cursor on (CreatedAt, Id), one extra row to know whether
    /// there is a next page, and only the data a summary needs (the author and the main photo).
    /// </summary>
    private async Task<CursorPageDto<PostSummaryDto>> ReadNewestFirstPageAsync(
        Guid userId, IQueryable<Post> posts, PageCursor? cursor, int limit, CancellationToken cancellationToken)
    {
        if (cursor is { } position)
        {
            var (createdAt, id) = (position.Timestamp, position.Id);
            posts = posts.Where(post => post.CreatedAt < createdAt || (post.CreatedAt == createdAt && post.Id.CompareTo(id) < 0));
        }

        var rows = await posts
            .OrderByDescending(post => post.CreatedAt)
            .ThenByDescending(post => post.Id)
            .Include(post => post.Author)
            .Include(post => post.Images.OrderBy(image => image.SortOrder).Take(1))
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var page = rows.Take(limit).ToList();
        var saved = await SavedAmongAsync(userId, page.Select(post => post.Id).ToList(), cancellationToken);

        return new CursorPageDto<PostSummaryDto>
        {
            Items = page.Select(post => mapper.ToSummary(post, userId, saved.Contains(post.Id))).ToList(),
            NextCursor = rows.Count > limit
                ? new PageCursor(page[^1].CreatedAt, page[^1].Id).Encode()
                : null,
        };
    }

    private async Task<HashSet<Guid>> SavedAmongAsync(
        Guid userId, IReadOnlyCollection<Guid> postIds, CancellationToken cancellationToken)
    {
        if (postIds.Count == 0)
        {
            return [];
        }

        var saved = await db.SavedPosts
            .AsNoTracking()
            .Where(bookmark => bookmark.UserId == userId && postIds.Contains(bookmark.PostId))
            .Select(bookmark => bookmark.PostId)
            .ToListAsync(cancellationToken);

        return saved.ToHashSet();
    }

    private static (int Limit, PageCursor? Cursor) ReadPaging(CursorQueryDto paging)
    {
        if (paging.Limit is < MinLimit or > MaxLimit)
        {
            throw new BadRequestException($"The limit must be between {MinLimit} and {MaxLimit}.");
        }

        return (paging.Limit, PageCursor.Decode(paging.Cursor));
    }

    // ---------- Details ----------

    private async Task<PostDetailsDto> BuildDetailsAsync(Post post, Guid userId, CancellationToken cancellationToken)
    {
        var commentCount = await db.Comments
            .AsNoTracking()
            .CountAsync(comment => comment.PostId == post.Id, cancellationToken);

        var isSaved = await db.SavedPosts
            .AsNoTracking()
            .AnyAsync(saved => saved.UserId == userId && saved.PostId == post.Id, cancellationToken);

        return mapper.ToDetails(post, userId, isSaved, commentCount);
    }

    private async Task EnsurePostExistsAsync(Guid postId, CancellationToken cancellationToken)
    {
        var exists = await db.Posts.AsNoTracking().AnyAsync(post => post.Id == postId, cancellationToken);
        if (!exists)
        {
            throw PostNotFound();
        }
    }

    private static NotFoundException PostNotFound() => new("The post was not found.");

    // ---------- Validation ----------

    private static void ValidateFeedFilters(PostFeedQueryDto query)
    {
        var errors = new List<string>();

        if (query.Type is { } type && !Enum.IsDefined(type))
        {
            errors.Add("The post type is not valid.");
        }

        if (query.Species is { } species && !Enum.IsDefined(species))
        {
            errors.Add("The species is not valid.");
        }

        if (query.Period is { } period && !Enum.IsDefined(period))
        {
            errors.Add("The period is not valid.");
        }

        if (query.Search is { Length: > MaxSearchLength } || query.Location is { Length: > MaxSearchLength })
        {
            errors.Add($"The search text and the location can have at most {MaxSearchLength} characters.");
        }

        if (errors.Count > 0)
        {
            throw new BadRequestException(string.Join(" ", errors));
        }
    }

    /// <summary>
    /// The edit form is checked against the STORED post type (it can't be changed): the same business rules as
    /// publishing (PostFormRules, which includes ValidateCrossField), plus the required members and text lengths.
    /// </summary>
    private static PostFormData ValidateUpdate(PostType storedType, UpdatePostRequestDto request, DateTimeOffset now)
    {
        var errors = new List<string>();

        if (request.Species is null)
        {
            errors.Add("The species is required.");
        }

        if (request.Latitude is null)
        {
            errors.Add("The latitude is required.");
        }

        if (request.Longitude is null)
        {
            errors.Add("The longitude is required.");
        }

        if (request.IncidentAt is null)
        {
            errors.Add("The date and time are required.");
        }

        if (errors.Count > 0)
        {
            throw new BadRequestException(string.Join(" ", errors));
        }

        var form = new PostFormData
        {
            Type = storedType,
            Species = request.Species!.Value,
            AnimalName = PostFormData.Normalize(request.AnimalName),
            Breed = PostFormData.Normalize(request.Breed),
            IdentifyingDetails = PostFormData.Normalize(request.IdentifyingDetails),
            Description = PostFormData.Normalize(request.Description),
            Latitude = request.Latitude!.Value,
            Longitude = request.Longitude!.Value,
            LocationDescription = PostFormData.Normalize(request.LocationDescription),
            IncidentAt = request.IncidentAt!.Value.ToUniversalTime(),
            IsLocationApproximate = request.IsLocationApproximate,
        };

        errors.AddRange(PostFormRules.Validate(form, now).Select(violation => violation.Message));
        CheckLength(errors, form.AnimalName, ValidationLimits.AnimalName, "The animal name");
        CheckLength(errors, form.Breed, ValidationLimits.Breed, "The breed");
        CheckLength(errors, form.IdentifyingDetails, ValidationLimits.IdentifyingDetails, "The identifying details");
        CheckLength(errors, form.Description, ValidationLimits.Description, "The description");
        CheckLength(errors, form.LocationDescription, ValidationLimits.LocationDescription, "The location description");

        if (errors.Count > 0)
        {
            throw new BadRequestException(string.Join(" ", errors));
        }

        return form;
    }

    private static (ReportReason Reason, string? Details) ValidateReport(ReportPostRequestDto request)
    {
        var errors = new List<string>();

        if (request.Reason is not { } reason || !Enum.IsDefined(reason))
        {
            throw new BadRequestException("The report reason is not valid.");
        }

        var details = PostFormData.Normalize(request.Details);

        if (reason == ReportReason.Other && details is null)
        {
            errors.Add("Please describe the problem.");
        }

        CheckLength(errors, details, ValidationLimits.ReportDetails, "The details");

        if (errors.Count > 0)
        {
            throw new BadRequestException(string.Join(" ", errors));
        }

        return (reason, details);
    }

    private static void CheckLength(List<string> errors, string? value, int maxLength, string name)
    {
        if (value is not null && value.Length > maxLength)
        {
            errors.Add($"{name} can have at most {maxLength} characters.");
        }
    }

    // ---------- Filters ----------

    private static string? Normalize(string? text) => PostFormData.Normalize(text);

    private static TimeSpan PeriodLength(DatePeriod period) => period switch
    {
        DatePeriod.Today => TimeSpan.FromDays(1),
        DatePeriod.Last7Days => TimeSpan.FromDays(7),
        DatePeriod.Last30Days => TimeSpan.FromDays(30),
        _ => throw new BadRequestException("The period is not valid."),
    };

    /// <summary>A LIKE "contains" pattern in which the user's text is taken literally (no wildcards).</summary>
    private static string ContainsPattern(string text) =>
        "%" + text
            .Replace(EscapeCharacter, EscapeCharacter + EscapeCharacter)
            .Replace("%", EscapeCharacter + "%")
            .Replace("_", EscapeCharacter + "_")
            .Replace("[", EscapeCharacter + "[")
        + "%";
}
