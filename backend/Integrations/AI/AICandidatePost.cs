using Reunio.Api.Models.Enums;

namespace Reunio.Api.Integrations.AI;

public class AICandidatePost
{
    public Guid PostId { get; set; }

    public AnimalSpecies Species { get; set; }

    public string? AnimalName { get; set; }

    public string? Breed { get; set; }

    public string? IdentifyingDetails { get; set; }

    public string? Description { get; set; }

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public string? LocationDescription { get; set; }

    public DateTimeOffset IncidentAt { get; set; }

    /// <summary>Short-lived read URLs. Generated for this call, never stored.</summary>
    public List<string> ImageUrls { get; set; } = new();
}
