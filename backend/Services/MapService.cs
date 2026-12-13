using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.Common;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Map;
using Reunio.Api.DTOs.Organizations;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services.Interfaces;
using Reunio.Api.Services.Mapping;

namespace Reunio.Api.Services;

/// <summary>
/// Markers for the visible map rectangle: active posts and active organizations inside <see cref="MapQueryDto"/>.
/// Resolved posts and inactive organizations stay out, the same rule the feed and the nearby-organization list use.
///
/// The contract is a bounding box, not a circle, so this does not call <see cref="OrganizationService.GetNearbyAsync"/>
/// (that one drops the corners of its pre-filter square). There is no reference point on the query, so
/// <see cref="OrganizationSummaryDto.DistanceKm"/> stays null; the client computes distance from the device when it has one.
///
/// Each kind is one projected query, capped at <see cref="MaxPosts"/> / <see cref="MaxOrganizations"/> (the client clusters).
/// The post query reads only the summary columns, the main photo and whether this viewer saved the post, then
/// <see cref="PostMapper"/> blurs an approximate location for everyone except the author. Private columns (email, the
/// external id, an organization's city) are not selected.
/// </summary>
public sealed class MapService(ReunioDbContext db, PostMapper mapper, TimeProvider time) : IMapService
{
    /// <summary>Newest active posts kept for one viewport.</summary>
    public const int MaxPosts = 200;

    /// <summary>Active organizations kept for one viewport, ordered by name then id.</summary>
    public const int MaxOrganizations = 200;

    // Same public columns as OrganizationService. DistanceKm is left unset: this query has no reference point.
    private static readonly Expression<Func<Organization, OrganizationSummaryDto>> ToSummary = organization =>
        new OrganizationSummaryDto
        {
            Id = organization.Id,
            Name = organization.Name,
            Type = organization.Type,
            Address = organization.Address,
            Latitude = organization.Latitude,
            Longitude = organization.Longitude,
            Phone = organization.Phone,
            Website = organization.Website,
            OpeningHours = organization.OpeningHours,
        };

    public async Task<MapResponseDto> GetMarkersAsync(Guid userId, MapQueryDto query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Validate(query);

        return new MapResponseDto
        {
            Posts = await LoadPostsAsync(userId, query, cancellationToken),
            Organizations = await LoadOrganizationsAsync(query, cancellationToken),
        };
    }

    private async Task<List<PostSummaryDto>> LoadPostsAsync(
        Guid userId, MapQueryDto query, CancellationToken cancellationToken)
    {
        if (!query.IncludeLost && !query.IncludeFound)
        {
            return [];
        }

        var posts = db.Posts.AsNoTracking().Where(post =>
            post.Status == PostStatus.Active
            && post.Latitude >= query.MinLatitude && post.Latitude <= query.MaxLatitude
            && post.Longitude >= query.MinLongitude && post.Longitude <= query.MaxLongitude);

        if (query.IncludeLost && !query.IncludeFound)
        {
            posts = posts.Where(post => post.Type == PostType.Lost);
        }
        else if (query.IncludeFound && !query.IncludeLost)
        {
            posts = posts.Where(post => post.Type == PostType.Found);
        }

        if (query.Species is { } species)
        {
            posts = posts.Where(post => post.Species == species);
        }

        if (query.Period is { } period)
        {
            // Same rolling window as PostService and the mobile filter: when the animal was lost or found,
            // not when the post was published, and not a calendar day.
            var since = time.GetUtcNow() - PeriodLength(period);
            posts = posts.Where(post => post.IncidentAt >= since);
        }

        // One statement: the row, its author's public fields, the main photo and this viewer's bookmark.
        // Membership uses the stored coordinates. Blur happens afterwards, in PostMapper.
        var rows = await posts
            .OrderByDescending(post => post.CreatedAt)
            .ThenByDescending(post => post.Id)
            .Take(MaxPosts)
            .Select(post => new
            {
                post.Id,
                post.AuthorId,
                post.Type,
                post.Status,
                post.Species,
                post.AnimalName,
                post.Breed,
                post.Description,
                post.IdentifyingDetails,
                post.LocationDescription,
                post.Latitude,
                post.Longitude,
                post.IsLocationApproximate,
                post.IncidentAt,
                post.CreatedAt,
                AuthorDisplayName = post.Author.DisplayName,
                AuthorProfileImageBlobName = post.Author.ProfileImageBlobName,
                AuthorDeletedAt = post.Author.DeletedAt,
                MainImageBlobName = post.Images
                    .OrderBy(image => image.SortOrder)
                    .Select(image => image.BlobName)
                    .FirstOrDefault(),
                IsSaved = post.SavedByUsers.Any(saved => saved.UserId == userId),
            })
            .ToListAsync(cancellationToken);

        return rows.Select(row => mapper.ToSummary(new Post
        {
            Id = row.Id,
            AuthorId = row.AuthorId,
            Type = row.Type,
            Status = row.Status,
            Species = row.Species,
            AnimalName = row.AnimalName,
            Breed = row.Breed,
            Description = row.Description,
            IdentifyingDetails = row.IdentifyingDetails,
            LocationDescription = row.LocationDescription,
            Latitude = row.Latitude,
            Longitude = row.Longitude,
            IsLocationApproximate = row.IsLocationApproximate,
            IncidentAt = row.IncidentAt,
            CreatedAt = row.CreatedAt,
            Author = new User
            {
                Id = row.AuthorId,
                DisplayName = row.AuthorDisplayName,
                ProfileImageBlobName = row.AuthorProfileImageBlobName,
                DeletedAt = row.AuthorDeletedAt,
            },
            Images = row.MainImageBlobName is null
                ? []
                : [new PostImage { BlobName = row.MainImageBlobName, SortOrder = 0 }],
        }, userId, row.IsSaved)).ToList();
    }

    private async Task<List<OrganizationSummaryDto>> LoadOrganizationsAsync(
        MapQueryDto query, CancellationToken cancellationToken)
    {
        if (!query.IncludeNgos && !query.IncludeClinics)
        {
            return [];
        }

        var organizations = db.Organizations.AsNoTracking().Where(organization =>
            organization.IsActive
            && organization.Latitude >= query.MinLatitude && organization.Latitude <= query.MaxLatitude
            && organization.Longitude >= query.MinLongitude && organization.Longitude <= query.MaxLongitude);

        if (query.IncludeNgos && !query.IncludeClinics)
        {
            organizations = organizations.Where(organization => organization.Type == OrganizationType.NGO);
        }
        else if (query.IncludeClinics && !query.IncludeNgos)
        {
            organizations = organizations.Where(organization => organization.Type == OrganizationType.VeterinaryClinic);
        }

        return await organizations
            .OrderBy(organization => organization.Name)
            .ThenBy(organization => organization.Id)
            .Take(MaxOrganizations)
            .Select(ToSummary)
            .ToListAsync(cancellationToken);
    }

    private static void Validate(MapQueryDto query)
    {
        var errors = new List<string>();

        RequireCoordinate(errors, query.MinLatitude, -90, 90, "minimum latitude");
        RequireCoordinate(errors, query.MaxLatitude, -90, 90, "maximum latitude");
        RequireCoordinate(errors, query.MinLongitude, -180, 180, "minimum longitude");
        RequireCoordinate(errors, query.MaxLongitude, -180, 180, "maximum longitude");

        if (double.IsFinite(query.MinLatitude) && double.IsFinite(query.MaxLatitude) && query.MinLatitude >= query.MaxLatitude)
        {
            errors.Add("MinLatitude must be less than MaxLatitude.");
        }

        if (double.IsFinite(query.MinLongitude) && double.IsFinite(query.MaxLongitude) && query.MinLongitude >= query.MaxLongitude)
        {
            errors.Add("MinLongitude must be less than MaxLongitude.");
        }

        if (query.Species is { } species && !Enum.IsDefined(species))
        {
            errors.Add("The species is not valid.");
        }

        if (query.Period is { } period && !Enum.IsDefined(period))
        {
            errors.Add("The period is not valid.");
        }

        if (errors.Count > 0)
        {
            throw new BadRequestException(string.Join(" ", errors));
        }
    }

    private static void RequireCoordinate(List<string> errors, double value, double min, double max, string name)
    {
        if (!double.IsFinite(value) || value < min || value > max)
        {
            errors.Add($"The {name} must be between {min} and {max}.");
        }
    }

    private static TimeSpan PeriodLength(DatePeriod period) => period switch
    {
        DatePeriod.Today => TimeSpan.FromDays(1),
        DatePeriod.Last7Days => TimeSpan.FromDays(7),
        DatePeriod.Last30Days => TimeSpan.FromDays(30),
        _ => throw new BadRequestException("The period is not valid."),
    };
}
