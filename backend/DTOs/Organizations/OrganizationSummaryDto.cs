using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.Organizations;

public class OrganizationSummaryDto
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public OrganizationType Type { get; set; }

    public string Address { get; set; } = string.Empty;

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public string? Phone { get; set; }

    public string? Website { get; set; }

    public string? OpeningHours { get; set; }

    /// <summary>Null when no reference point (location) was provided.</summary>
    public double? DistanceKm { get; set; }
}
