namespace Reunio.Api.DTOs.Users;

/// <summary>Public information about a user (authors, commenters). Never includes the email.</summary>
public class UserSummaryDto
{
    public Guid Id { get; set; }

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Short-lived read URL generated for this response. Null when there's no photo.</summary>
    public string? ProfileImageUrl { get; set; }

    /// <summary>True for anonymized accounts; the app shows its own localized "Deleted user" label.</summary>
    public bool IsDeleted { get; set; }
}
