using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Notifications;
using Reunio.Api.Services.Interfaces;

namespace Reunio.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/notifications")]
public class NotificationsController(INotificationService notifications, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CursorPageDto<NotificationDto>>> Get(
        [FromQuery] CursorQueryDto paging, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await notifications.GetAsync(userId, paging, ct));
    }

    /// <summary>Drives the unread badge on the Notifications tab.</summary>
    [HttpGet("unread-count")]
    public async Task<ActionResult<int>> GetUnreadCount(CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await notifications.GetUnreadCountAsync(userId, ct));
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        await notifications.MarkReadAsync(userId, id, ct);
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        await notifications.MarkAllReadAsync(userId, ct);
        return NoContent();
    }
}
