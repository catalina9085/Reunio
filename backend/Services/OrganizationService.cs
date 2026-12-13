using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.Common;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Organizations;
using Reunio.Api.Models.Entities;
using Reunio.Api.Services.Interfaces;

namespace Reunio.Api.Services;

/// <summary>
/// Read-only access to the animal welfare NGOs and veterinary clinics. Only ACTIVE organizations are ever returned.
///
/// "Nearby" works in two steps so the table is never loaded whole: the database narrows the candidates with the
/// indexed bounding box of the circle (<see cref="GeoMath.BoundingBox"/>), then the exact great-circle distance
/// (<see cref="GeoMath.HaversineKm"/>) trims the corners, orders and caps the result in memory.
/// </summary>
public sealed class OrganizationService(ReunioDbContext db) : IOrganizationService
{
    // The same limits as the [Range] attributes of NearbyOrganizationsQueryDto. The controller's model validation
    // rejects bad requests first; they are repeated here because PostAnalysisService calls this service directly.
    private const double MinRadiusKm = 1;
    private const double MaxRadiusKm = 200;
    private const int MinLimit = 1;
    private const int MaxLimit = 50;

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

    public async Task<IReadOnlyList<OrganizationSummaryDto>> GetNearbyAsync(
        NearbyOrganizationsQueryDto query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        Validate(query);

        var box = GeoMath.BoundingBox(query.Latitude, query.Longitude, query.RadiusKm);

        var candidates = db.Organizations
            .AsNoTracking()
            .Where(organization => organization.IsActive
                                   && organization.Latitude >= box.MinLat && organization.Latitude <= box.MaxLat
                                   && organization.Longitude >= box.MinLon && organization.Longitude <= box.MaxLon);

        if (query.Type is { } type)
        {
            candidates = candidates.Where(organization => organization.Type == type);
        }

        var inBox = await candidates.Select(ToSummary).ToListAsync(cancellationToken);

        var nearby = inBox
            .Select(organization => (Organization: organization, Distance: GeoMath.HaversineKm(
                query.Latitude, query.Longitude, organization.Latitude, organization.Longitude)))
            .Where(item => item.Distance <= query.RadiusKm)
            // Nearest first; the name and id only make equal distances deterministic.
            .OrderBy(item => item.Distance)
            .ThenBy(item => item.Organization.Name, StringComparer.Ordinal)
            .ThenBy(item => item.Organization.Id)
            .Take(query.Limit)
            .ToList();

        foreach (var (organization, distance) in nearby)
        {
            // Rounded only for display, after the exact distance has decided the order.
            organization.DistanceKm = Math.Round(distance, 2);
        }

        return nearby.Select(item => item.Organization).ToList();
    }

    public async Task<OrganizationSummaryDto> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        // An inactive organization is hidden everywhere, so asking for it directly is "not found" too.
        var organization = await db.Organizations
            .AsNoTracking()
            .Where(candidate => candidate.Id == id && candidate.IsActive)
            .Select(ToSummary)
            .FirstOrDefaultAsync(cancellationToken);

        return organization ?? throw new NotFoundException("The organization was not found.");
    }

    private static void Validate(NearbyOrganizationsQueryDto query)
    {
        var errors = new List<string>();

        if (!double.IsFinite(query.Latitude) || query.Latitude is < -90 or > 90)
        {
            errors.Add("The latitude must be between -90 and 90.");
        }

        if (!double.IsFinite(query.Longitude) || query.Longitude is < -180 or > 180)
        {
            errors.Add("The longitude must be between -180 and 180.");
        }

        if (!double.IsFinite(query.RadiusKm) || query.RadiusKm < MinRadiusKm || query.RadiusKm > MaxRadiusKm)
        {
            errors.Add($"The radius must be between {MinRadiusKm} and {MaxRadiusKm} km.");
        }

        if (query.Limit is < MinLimit or > MaxLimit)
        {
            errors.Add($"The limit must be between {MinLimit} and {MaxLimit}.");
        }

        if (query.Type is { } type && !Enum.IsDefined(type))
        {
            errors.Add("The organization type is not valid.");
        }

        if (errors.Count > 0)
        {
            throw new BadRequestException(string.Join(" ", errors));
        }
    }
}
