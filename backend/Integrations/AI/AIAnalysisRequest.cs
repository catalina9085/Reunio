using Reunio.Api.Models.Enums;

namespace Reunio.Api.Integrations.AI;

/// <summary>What the AI service receives: the new report plus the candidate posts to compare against.</summary>
public class AIAnalysisRequest
{
    /// <summary>"ro" or "en": the language the AI must write observations, recommendations and reasons in. Enum values are never translated.</summary>
    public string Language { get; set; } = "en";

    public PostType Type { get; set; }

    public AnimalSpecies Species { get; set; }

    public string? AnimalName { get; set; }

    public string? Breed { get; set; }

    public string? IdentifyingDetails { get; set; }

    public string? Description { get; set; }

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public string? LocationDescription { get; set; }

    public DateTimeOffset IncidentAt { get; set; }

    /// <summary>Short-lived read URLs of the staged photos. Generated for this call, never stored.</summary>
    public List<string> ImageUrls { get; set; } = new();

    /// <summary>
    /// Existing posts of the opposite type, pre-filtered by the backend (active, not the author's own,
    /// compatible species, within the radius). The AI may only score these.
    /// </summary>
    public List<AICandidatePost> Candidates { get; set; } = new();
}
