using Reunio.Api.DTOs.Organizations;

namespace Reunio.Api.DTOs.AI;

/// <summary>Result of the analysis step, shown on the "AI results" screen. None of it is stored in the database.</summary>
public class AnalyzePostResponseDto
{
    /// <summary>Opaque, signed and time-limited. Send it to POST /api/posts to publish.</summary>
    public string Ticket { get; set; } = string.Empty;

    /// <summary>After this time the ticket can no longer be published.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>False when the AI service failed: there are no suggestions or condition report, but publishing still works.</summary>
    public bool IsAiAvailable { get; set; } = true;

    /// <summary>Condition report. Found reports only; null for Lost reports.</summary>
    public AIAnalysisDto? Analysis { get; set; }

    /// <summary>Possible matches among active reports of the opposite type.</summary>
    public List<PostMatchDto> Matches { get; set; } = new();

    /// <summary>Real NGOs and clinics from the Organizations table near the location. Found reports only.</summary>
    public List<OrganizationSummaryDto> NearbyOrganizations { get; set; } = new();
}
