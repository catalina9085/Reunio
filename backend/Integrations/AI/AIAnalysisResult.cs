using Reunio.Api.Models.Enums;

namespace Reunio.Api.Integrations.AI;

public class AIAnalysisResult
{
    /// <summary>Only filled in for Found reports.</summary>
    public AIConditionReport? Condition { get; set; }

    public List<AIMatchResult> Matches { get; set; } = new();
}

public class AIConditionReport
{
    public List<string> Observations { get; set; } = new();

    public string? CareRecommendation { get; set; }

    public UrgencyLevel? Urgency { get; set; }
}

public class AIMatchResult
{
    public Guid PostId { get; set; }

    /// <summary>0.0 to 1.0.</summary>
    public double Score { get; set; }

    public List<string> Reasons { get; set; } = new();
}
