using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.AI;

/// <summary>
/// The animal condition report for Found reports: cautious, photo-based observations.
/// Never a medical diagnosis. Free text is written in the language of the request.
/// </summary>
public class AIAnalysisDto
{
    public List<string> Observations { get; set; } = new();

    public string? CareRecommendation { get; set; }

    public UrgencyLevel? Urgency { get; set; }

    /// <summary>Always set by the server; the app shows the localized text for this code.</summary>
    public string DisclaimerCode { get; set; } = AnalysisDisclaimerCodes.PhotoBasedObservationsOnly;
}
