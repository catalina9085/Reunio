using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Notifications;

namespace Reunio.Api.Services.Interfaces;

public interface INotificationService
{
    /// <summary>Newest first; cursor on (CreatedAt, Id).</summary>
    Task<CursorPageDto<NotificationDto>> GetAsync(Guid userId, CursorQueryDto paging, CancellationToken cancellationToken);

    /// <summary>Notifications with ReadAt == null.</summary>
    Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Sets ReadAt if it is still null. Never changes any post or match.</summary>
    Task MarkReadAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken);

    Task MarkAllReadAsync(Guid userId, CancellationToken cancellationToken);
}
