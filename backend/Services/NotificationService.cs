using Microsoft.EntityFrameworkCore;
using Reunio.Api.Common;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Notifications;
using Reunio.Api.Services.Interfaces;
using Reunio.Api.Services.Mapping;

namespace Reunio.Api.Services;

/// <summary>
/// The current user's in-app notifications: list, unread count, and mark-as-read.
///
/// Rules this service enforces (the controller only forwards):
///  - The list is newest first and keyset-paged on (CreatedAt, Id): the next page is "strictly before the cursor",
///    so a notification that arrives while the user scrolls belongs on the first page and nothing is repeated or
///    skipped. Only the caller's rows are visible.
///  - A page loads the notification, both posts and their authors, then each post's main photo (split queries, so
///    two collection includes cannot multiply rows), then which of those posts the caller saved. The number of
///    queries does not grow with the page. Reads are AsNoTracking.
///  - Marking one notification sets ReadAt only while it is still null, and only when it belongs to the caller.
///    A missing id and someone else's id are the same 404, so existence of another user's notification is not
///    revealed. Marking one that is already read keeps the original ReadAt. Neither operation changes a post.
///  - Mark all sets ReadAt on the caller's unread rows only, in one statement, and leaves already-read timestamps
///    and everyone else's rows alone.
///  - This service does not create notifications. Possible-match rows are inserted by
///    <see cref="PostPublishingService"/> inside the publish transaction. An activity row is inserted by
///    <see cref="CommentService"/> in the same save as the comment. Resolving a post inserts nothing: the only
///    defined recipient of a report update is the report's owner, and the owner is the one who resolved it.
/// </summary>
public sealed class NotificationService(
    ReunioDbContext db,
    PostMapper mapper,
    TimeProvider time,
    ILogger<NotificationService> logger) : INotificationService
{
    private const int MinLimit = 1;
    private const int MaxLimit = 50;

    public async Task<CursorPageDto<NotificationDto>> GetAsync(
        Guid userId, CursorQueryDto paging, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paging);

        if (paging.Limit is < MinLimit or > MaxLimit)
        {
            throw new BadRequestException($"The limit must be between {MinLimit} and {MaxLimit}.");
        }

        var cursor = PageCursor.Decode(paging.Cursor);
        var limit = paging.Limit;

        var notifications = db.Notifications.AsNoTracking().Where(notification => notification.RecipientId == userId);

        if (cursor is { } position)
        {
            var (createdAt, id) = (position.Timestamp, position.Id);
            notifications = notifications.Where(notification =>
                notification.CreatedAt < createdAt
                || (notification.CreatedAt == createdAt && notification.Id.CompareTo(id) < 0));
        }

        // Split queries: the page (with both posts and their authors), then each post's main photo. A single query
        // would cross-join the two photo collections. The count stays fixed however many notifications are on the page.
        var rows = await notifications
            .OrderByDescending(notification => notification.CreatedAt)
            .ThenByDescending(notification => notification.Id)
            .Include(notification => notification.Post)
                .ThenInclude(post => post.Author)
            .Include(notification => notification.Post)
                .ThenInclude(post => post.Images.OrderBy(image => image.SortOrder).Take(1))
            .Include(notification => notification.RelatedPost)
                .ThenInclude(post => post!.Author)
            .Include(notification => notification.RelatedPost)
                .ThenInclude(post => post!.Images.OrderBy(image => image.SortOrder).Take(1))
            .AsSplitQuery()
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var page = rows.Take(limit).ToList();
        var saved = await SavedAmongAsync(
            userId,
            page.Select(notification => notification.PostId)
                .Concat(page.Where(notification => notification.RelatedPostId is not null)
                    .Select(notification => notification.RelatedPostId!.Value))
                .Distinct()
                .ToList(),
            cancellationToken);

        return new CursorPageDto<NotificationDto>
        {
            Items = page.Select(notification => mapper.ToNotification(notification, userId, saved)).ToList(),
            NextCursor = rows.Count > limit
                ? new PageCursor(page[^1].CreatedAt, page[^1].Id).Encode()
                : null,
        };
    }

    public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Notifications.AsNoTracking()
            .CountAsync(
                notification => notification.RecipientId == userId && notification.ReadAt == null,
                cancellationToken);

    public async Task MarkReadAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();

        // Conditional, so two concurrent taps cannot each write a different ReadAt, and an already-read row is
        // left untouched. The post (and any match it came from) is not loaded and not updated.
        var updated = await db.Notifications
            .Where(notification => notification.Id == notificationId
                                   && notification.RecipientId == userId
                                   && notification.ReadAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(notification => notification.ReadAt, (DateTimeOffset?)now),
                cancellationToken);

        if (updated > 0)
        {
            logger.LogInformation("A notification was marked as read. Notification {NotificationId}.", notificationId);
            return;
        }

        // Missing and belonging to someone else are the same answer: the caller learns nothing about the other row.
        var mine = await db.Notifications.AsNoTracking()
            .AnyAsync(
                notification => notification.Id == notificationId && notification.RecipientId == userId,
                cancellationToken);

        if (!mine)
        {
            throw new NotFoundException("The notification was not found.");
        }
    }

    public async Task MarkAllReadAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();

        var updated = await db.Notifications
            .Where(notification => notification.RecipientId == userId && notification.ReadAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(notification => notification.ReadAt, (DateTimeOffset?)now),
                cancellationToken);

        if (updated > 0)
        {
            logger.LogInformation("Marked {Count} notification(s) as read.", updated);
        }
    }

    private async Task<HashSet<Guid>> SavedAmongAsync(
        Guid userId, IReadOnlyCollection<Guid> postIds, CancellationToken cancellationToken)
    {
        if (postIds.Count == 0)
        {
            return [];
        }

        var saved = await db.SavedPosts
            .AsNoTracking()
            .Where(bookmark => bookmark.UserId == userId && postIds.Contains(bookmark.PostId))
            .Select(bookmark => bookmark.PostId)
            .ToListAsync(cancellationToken);

        return saved.ToHashSet();
    }
}
