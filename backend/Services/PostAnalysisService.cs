using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.DTOs.AI;
using Reunio.Api.DTOs.Organizations;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Integrations.AI;
using Reunio.Api.Integrations.Storage;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services.Analysis;
using Reunio.Api.Services.Interfaces;
using Reunio.Api.Services.Mapping;
using Reunio.Api.Services.Validation;

namespace Reunio.Api.Services;

/// <inheritdoc cref="IPostAnalysisService"/>
public sealed class PostAnalysisService(
    ReunioDbContext db,
    IAIClient ai,
    IBlobStorageService blobs,
    IOrganizationService organizations,
    IAnalysisTicketService tickets,
    PostMapper mapper,
    IOptions<MatchingOptions> matchingOptions,
    IOptions<StorageOptions> storageOptions,
    TimeProvider time,
    ILogger<PostAnalysisService> logger) : IPostAnalysisService
{
    private const int MaxReasons = 3;
    private const int MaxReasonLength = 200;
    private const int MaxObservations = 8;
    private const int MaxObservationLength = 300;
    private const int MaxCareRecommendationLength = 1000;

    public async Task<AnalyzePostResponseDto> AnalyzeAsync(
        Guid userId,
        string language,
        AnalyzePostRequestDto request,
        IReadOnlyList<IFormFile> photos,
        CancellationToken cancellationToken)
    {
        var matching = matchingOptions.Value;
        var storage = storageOptions.Value;
        var now = time.GetUtcNow();

        // 1. Validate everything before touching storage or the AI.
        var form = PostFormData.From(request);
        var errors = PostFormRules.Validate(form, now).Select(violation => violation.Message).ToList();
        var inspection = await PhotoRules.InspectAsync(photos, storage, cancellationToken);
        errors.AddRange(inspection.Errors);

        if (errors.Count > 0)
        {
            throw new BadRequestException(string.Join(" ", errors));
        }

        // 2. Candidates come from the database, never from the client or the AI.
        var candidates = await FindCandidatesAsync(userId, form, cancellationToken);

        // 3. Stage the photos under drafts/. They are promoted on publish and expire otherwise.
        var analysisId = Guid.NewGuid();
        var staged = await StagePhotosAsync(userId, analysisId, photos, inspection.Photos, cancellationToken);

        // 4. Ask the AI. A Lost report with no candidates has nothing to analyze.
        var isAiAvailable = true;
        var aiResult = new AIAnalysisResult();

        if (form.Type == PostType.Found || candidates.Count > 0)
        {
            try
            {
                var aiRequest = BuildAiRequest(language, form, staged, candidates, storage);
                aiResult = await ai.AnalyzeAsync(aiRequest, cancellationToken)
                           ?? throw new InvalidOperationException("The AI client returned no result.");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Publishing must not depend on the AI being up: report it and carry on without suggestions.
                logger.LogWarning(exception, "AI analysis failed; continuing without suggestions.");
                isAiAvailable = false;
                aiResult = new AIAnalysisResult();
            }
        }

        // 5. The AI output is untrusted: keep only candidate ids we sent, clamp and sanitize.
        var matches = ValidateMatches(aiResult, candidates, matching);
        var condition = form.Type == PostType.Found ? SanitizeCondition(aiResult.Condition) : null;

        // 6. The ticket carries what publishing needs; the response carries what the user sees.
        var expiresAt = now.AddMinutes(matching.AnalysisLifetimeMinutes);
        var session = new AnalysisSession
        {
            AnalysisId = analysisId,
            UserId = userId,
            IssuedAt = now,
            ExpiresAt = expiresAt,
            Form = form,
            Photos = staged,
            Candidates = matches.Select(match => new AnalysisCandidate(match.PostId, match.Score)).ToList(),
        };

        var response = new AnalyzePostResponseDto
        {
            Ticket = tickets.Issue(session),
            ExpiresAt = expiresAt,
            IsAiAvailable = isAiAvailable,
            Analysis = condition,
            Matches = await BuildMatchDtosAsync(userId, matches, candidates, matching, cancellationToken),
        };

        if (form.Type == PostType.Found)
        {
            response.NearbyOrganizations = (await organizations.GetNearbyAsync(
                new NearbyOrganizationsQueryDto
                {
                    Latitude = form.Latitude,
                    Longitude = form.Longitude,
                    RadiusKm = matching.NearbyOrganizationsRadiusKm,
                    Limit = matching.MaxNearbyOrganizations,
                },
                cancellationToken)).ToList();
        }

        return response;
    }

    private async Task<List<Post>> FindCandidatesAsync(Guid userId, PostFormData form, CancellationToken cancellationToken)
    {
        var matching = matchingOptions.Value;
        var opposite = PostFormRules.Opposite(form.Type);
        var box = GeoMath.BoundingBox(form.Latitude, form.Longitude, matching.CandidateRadiusKm);

        var query = db.Posts
            .AsNoTracking()
            .Include(post => post.Author)
            .Include(post => post.Images)
            .Where(post => post.Status == PostStatus.Active
                           && post.Type == opposite
                           && post.AuthorId != userId
                           && post.Latitude >= box.MinLat && post.Latitude <= box.MaxLat
                           && post.Longitude >= box.MinLon && post.Longitude <= box.MaxLon);

        if (form.Species != AnimalSpecies.Unknown)
        {
            // Unknown (Found posts only) is a wildcard in both directions.
            query = query.Where(post => post.Species == form.Species || post.Species == AnimalSpecies.Unknown);
        }

        var posts = await query
            .OrderByDescending(post => post.CreatedAt)
            .ThenByDescending(post => post.Id)
            .Take(matching.MaxCandidates)
            .ToListAsync(cancellationToken);

        // The box contains the circle; trim the corners with the exact distance.
        return posts
            .Where(post => GeoMath.HaversineKm(form.Latitude, form.Longitude, post.Latitude, post.Longitude)
                           <= matching.CandidateRadiusKm)
            .ToList();
    }

    private async Task<List<StagedPhoto>> StagePhotosAsync(
        Guid userId,
        Guid analysisId,
        IReadOnlyList<IFormFile> photos,
        IReadOnlyList<PhotoFingerprint> fingerprints,
        CancellationToken cancellationToken)
    {
        var storage = storageOptions.Value;
        var prefix = AnalysisTicketService.StagedPrefix(storage, userId, analysisId);
        var staged = new List<StagedPhoto>();

        try
        {
            for (var index = 0; index < photos.Count; index++)
            {
                var fingerprint = fingerprints[index];
                var blobName = $"{prefix}{index}{PhotoRules.ExtensionFor(fingerprint.ContentType)}";

                await using var stream = photos[index].OpenReadStream();
                await blobs.UploadAsync(BlobContainerKind.PostImages, blobName, stream, fingerprint.ContentType, cancellationToken);

                // The fingerprint is what lets publish prove it carries exactly these photos.
                staged.Add(new StagedPhoto(blobName, fingerprint.ContentType, index, fingerprint.Length, fingerprint.Sha256));
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Best effort: whatever is left is removed by the drafts/ lifecycle rule.
            foreach (var photo in staged)
            {
                try
                {
                    await blobs.DeleteAsync(BlobContainerKind.PostImages, photo.BlobName, CancellationToken.None);
                }
                catch (Exception cleanupException)
                {
                    logger.LogWarning(cleanupException, "Could not remove a staged photo after an upload failure.");
                }
            }

            throw new DependencyFailureException("The photos could not be uploaded. Please try again.", exception);
        }

        return staged;
    }

    private AIAnalysisRequest BuildAiRequest(
        string language, PostFormData form, IReadOnlyList<StagedPhoto> staged, IReadOnlyList<Post> candidates, StorageOptions storage)
    {
        var lifetime = TimeSpan.FromMinutes(storage.ReadUrlLifetimeMinutes);

        return new AIAnalysisRequest
        {
            Language = language,
            Type = form.Type,
            Species = form.Species,
            AnimalName = form.AnimalName,
            Breed = form.Breed,
            IdentifyingDetails = form.IdentifyingDetails,
            Description = form.Description,
            Latitude = form.Latitude,
            Longitude = form.Longitude,
            LocationDescription = form.LocationDescription,
            IncidentAt = form.IncidentAt,
            ImageUrls = staged
                .Select(photo => blobs.GetReadUri(BlobContainerKind.PostImages, photo.BlobName, lifetime).ToString())
                .ToList(),
            Candidates = candidates.Select(post => new AICandidatePost
            {
                PostId = post.Id,
                Species = post.Species,
                AnimalName = post.AnimalName,
                Breed = post.Breed,
                IdentifyingDetails = post.IdentifyingDetails,
                Description = post.Description,
                Latitude = post.Latitude,
                Longitude = post.Longitude,
                LocationDescription = post.LocationDescription,
                IncidentAt = post.IncidentAt,
                ImageUrls = post.Images
                    .OrderBy(image => image.SortOrder)
                    .Select(image => blobs.GetReadUri(BlobContainerKind.PostImages, image.BlobName, lifetime).ToString())
                    .ToList(),
            }).ToList(),
        };
    }

    /// <summary>Keeps only ids that were sent to the AI, one result per id, valid scores, above the suggestion threshold.</summary>
    private List<ValidatedMatch> ValidateMatches(
        AIAnalysisResult result, IReadOnlyList<Post> candidates, MatchingOptions matching)
    {
        var sentIds = candidates.Select(post => post.Id).ToHashSet();
        var rejected = 0;

        var valid = new List<ValidatedMatch>();
        foreach (var group in result.Matches.GroupBy(match => match.PostId))
        {
            if (!sentIds.Contains(group.Key))
            {
                rejected++;
                continue;
            }

            var best = group.Where(match => double.IsFinite(match.Score)).OrderByDescending(match => match.Score).FirstOrDefault();
            if (best is null)
            {
                rejected++;
                continue;
            }

            var score = Math.Clamp(best.Score, 0, 1);
            if (score < matching.MinSuggestionScore)
            {
                continue;
            }

            var reasons = best.Reasons
                .Where(reason => !string.IsNullOrWhiteSpace(reason))
                .Select(reason => Truncate(reason.Trim(), MaxReasonLength))
                .Take(MaxReasons)
                .ToList();

            valid.Add(new ValidatedMatch(group.Key, score, reasons));
        }

        if (rejected > 0)
        {
            logger.LogWarning("Discarded {Rejected} AI match(es) that were not valid candidates.", rejected);
        }

        return valid
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.PostId)
            .Take(matching.MaxMatchesReturned)
            .ToList();
    }

    private static AIAnalysisDto? SanitizeCondition(AIConditionReport? report)
    {
        if (report is null)
        {
            return null;
        }

        return new AIAnalysisDto
        {
            Observations = report.Observations
                .Where(observation => !string.IsNullOrWhiteSpace(observation))
                .Select(observation => Truncate(observation.Trim(), MaxObservationLength))
                .Take(MaxObservations)
                .ToList(),
            CareRecommendation = string.IsNullOrWhiteSpace(report.CareRecommendation)
                ? null
                : Truncate(report.CareRecommendation.Trim(), MaxCareRecommendationLength),
            Urgency = report.Urgency is { } urgency && Enum.IsDefined(urgency) ? urgency : null,
        };
    }

    private async Task<List<PostMatchDto>> BuildMatchDtosAsync(
        Guid userId,
        IReadOnlyList<ValidatedMatch> matches,
        IReadOnlyList<Post> candidates,
        MatchingOptions matching,
        CancellationToken cancellationToken)
    {
        if (matches.Count == 0)
        {
            return new List<PostMatchDto>();
        }

        var ids = matches.Select(match => match.PostId).ToList();
        var savedIds = (await db.SavedPosts
                .AsNoTracking()
                .Where(saved => saved.UserId == userId && ids.Contains(saved.PostId))
                .Select(saved => saved.PostId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var byId = candidates.ToDictionary(post => post.Id);

        return matches.Select(match => new PostMatchDto
        {
            Post = mapper.ToSummary(byId[match.PostId], userId, savedIds.Contains(match.PostId)),
            Confidence = matching.ToConfidence(match.Score),
            Reasons = match.Reasons.ToList(),
        }).ToList();
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private sealed record ValidatedMatch(Guid PostId, double Score, IReadOnlyList<string> Reasons);
}
