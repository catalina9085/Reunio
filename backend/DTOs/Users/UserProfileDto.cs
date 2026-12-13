namespace Reunio.Api.DTOs.Users;

/// <summary>The signed-in user's own profile.</summary>
public class UserProfileDto
{
    public Guid Id { get; set; }

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Null when the identity provider didn't supply an email.</summary>
    public string? Email { get; set; }

    public string? ProfileImageUrl { get; set; }

    public NotificationPreferencesDto NotificationPreferences { get; set; } = new();
}
