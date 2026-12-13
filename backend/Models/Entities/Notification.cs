using Reunio.Api.Models.Enums;

namespace Reunio.Api.Models.Entities;

/// <summary>
/// An in-app notification. No presentation text is stored: the mobile app builds the
/// (Romanian) text from <see cref="Type"/> and the referenced posts.
/// </summary>
public class Notification
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid RecipientId { get; set; }

    public NotificationType Type { get; set; }

    /// <summary>The post to open when the notification is tapped. For PossibleMatch: the newly published post.</summary>
    public Guid PostId { get; set; }

    /// <summary>For PossibleMatch (required): the recipient's own report that the new post may match.</summary>
    public Guid? RelatedPostId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Null means unread. Opening a notification only sets this; it never confirms a match.</summary>
    public DateTimeOffset? ReadAt { get; set; }

    /// <summary>Derived from <see cref="ReadAt"/>; not a database column.</summary>
    public bool IsRead => ReadAt.HasValue;

    public User Recipient { get; set; } = null!;

    public Post Post { get; set; } = null!;

    public Post? RelatedPost { get; set; }
}
