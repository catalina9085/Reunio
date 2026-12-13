using Reunio.Api.Models.Enums;

namespace Reunio.Api.Models.Entities;

/// <summary>An animal welfare NGO or a veterinary clinic.</summary>
public class Organization
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public OrganizationType Type { get; set; }

    public string Address { get; set; } = string.Empty;

    public string? City { get; set; }

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    public string? Website { get; set; }

    /// <summary>Free text, e.g. "Mon–Fri 09:00–18:00" or "Open 24/7".</summary>
    public string? OpeningHours { get; set; }

    public bool IsActive { get; set; } = true;
}
