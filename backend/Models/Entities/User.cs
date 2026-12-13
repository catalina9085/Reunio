namespace Reunio.Api.Models.Entities;

/// <summary>The local application profile linked to a Microsoft Entra External ID identity.</summary>
public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Stable identifier from Microsoft Entra (the "oid" or "sub" claim of the access token).
    /// The row is created on first sign-in. Replaced by a placeholder when the account is deleted.
    /// </summary>
    public string ExternalUserId { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Optional: the identity token doesn't always contain an email claim.</summary>
    public string? Email { get; set; }

    /// <summary>Blob name of the profile photo (never a URL; read URLs are generated per response).</summary>
    public string? ProfileImageBlobName { get; set; }

    // In-app notification preferences. A notification of a type is only created when enabled.
    public bool NotifyPossibleMatches { get; set; } = true;

    public bool NotifyReportUpdates { get; set; } = true;

    public bool NotifyActivity { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Set when the account was deleted (anonymized). The row and the user's content remain.</summary>
    public DateTimeOffset? DeletedAt { get; set; }

    public bool IsDeleted => DeletedAt.HasValue;

    public ICollection<Post> Posts { get; set; } = new List<Post>();

    public ICollection<Comment> Comments { get; set; } = new List<Comment>();

    public ICollection<SavedPost> SavedPosts { get; set; } = new List<SavedPost>();

    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();

    /// <summary>
    /// Account deletion for v1: remove personal data but keep the row, so posts and comments
    /// keep a valid author. The caller must also delete the profile blob and the user's
    /// saved posts/notifications. The original external id is released so the same person
    /// signing in again gets a new, empty profile.
    /// </summary>
    public void Anonymize(DateTimeOffset now)
    {
        ExternalUserId = $"deleted:{Id:N}";
        DisplayName = "Deleted user";
        Email = null;
        ProfileImageBlobName = null;
        NotifyPossibleMatches = false;
        NotifyReportUpdates = false;
        NotifyActivity = false;
        DeletedAt = now;
    }
}
