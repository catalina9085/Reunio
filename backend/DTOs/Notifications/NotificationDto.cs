using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.Notifications;

/// <summary>No display text: the mobile app builds the (localized) wording from Type and the posts.</summary>
public class NotificationDto
{
    public Guid Id { get; set; }

    public NotificationType Type { get; set; }

    /// <summary>The post to open when the notification is tapped (for PossibleMatch: the newly published post).</summary>
    public PostSummaryDto Post { get; set; } = null!;

    /// <summary>For PossibleMatch: the recipient's own report that may match.</summary>
    public PostSummaryDto? RelatedPost { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Null means unread.</summary>
    public DateTimeOffset? ReadAt { get; set; }
}
