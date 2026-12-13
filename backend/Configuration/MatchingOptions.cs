using Reunio.Api.Models.Enums;

namespace Reunio.Api.Configuration;

/// <summary>Tunable thresholds for AI matching and notifications ("Matching" section).</summary>
public class MatchingOptions
{
    public const string SectionName = "Matching";

    /// <summary>Minimum AI score for a candidate to be shown to the person creating a report.</summary>
    public double MinSuggestionScore { get; set; } = 0.45;

    /// <summary>
    /// Minimum score (from the signed ticket, so it can't be forged) for the owner of an existing
    /// report to be notified. Higher than the suggestion threshold so weak matches don't alert anyone.
    /// </summary>
    public double MinNotificationScore { get; set; } = 0.65;

    /// <summary>Scores at or above this are presented as "Likely"; below it as "Possible". The raw score is never exposed.</summary>
    public double LikelyMatchScore { get; set; } = 0.80;

    /// <summary>Maximum number of notifications created when one post is published.</summary>
    public int MaxNotificationsPerPost { get; set; } = 5;

    /// <summary>Maximum number of candidate posts sent to the AI.</summary>
    public int MaxCandidates { get; set; } = 30;

    /// <summary>Maximum number of matches returned to the client (and kept in the ticket).</summary>
    public int MaxMatchesReturned { get; set; } = 5;

    /// <summary>Candidates must be within this distance of the new report (re-checked on publish).</summary>
    public double CandidateRadiusKm { get; set; } = 150;

    /// <summary>
    /// How long an analysis ticket (and its staged photos) can be published. Kept well below the
    /// blob lifecycle rule for drafts/ (which can only work in whole days).
    /// </summary>
    public int AnalysisLifetimeMinutes { get; set; } = 120;

    public double NearbyOrganizationsRadiusKm { get; set; } = 50;

    public int MaxNearbyOrganizations { get; set; } = 5;

    public MatchConfidence ToConfidence(double score) =>
        score >= LikelyMatchScore ? MatchConfidence.Likely : MatchConfidence.Possible;
}
