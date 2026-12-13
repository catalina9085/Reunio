namespace Reunio.Api.Models.Enums;

/// <summary>
/// Coarse confidence shown to the user instead of a precise AI score.
/// Never persisted. Always a suggestion, never a confirmed identification.
/// </summary>
public enum MatchConfidence
{
    Possible,
    Likely
}
