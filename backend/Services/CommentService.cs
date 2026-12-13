using Microsoft.EntityFrameworkCore;
using Reunio.Api.Common;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Comments;
using Reunio.Api.DTOs.Common;
using Reunio.Api.Models;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services.Analysis;
using Reunio.Api.Services.Interfaces;
using Reunio.Api.Services.Mapping;

namespace Reunio.Api.Services;

/// <summary>
/// Reading and writing the comments of a post.
///
/// Rules this service enforces (the controller only forwards):
///  - The list is chronological (oldest first) and keyset-paged on (CreatedAt, Id): the next page is "strictly after
///    the cursor", so a comment added while the user scrolls shows up on the last page and nothing is repeated or
///    skipped. A page is two queries (does the post exist, then the comments with only the author columns the
///    response needs), read-only (AsNoTracking): no N+1.
///  - A missing post is a 404 for both operations, like in <see cref="PostService"/>. A RESOLVED post stays
///    reachable (details, bookmarks, notifications) and nothing in the contract or the mobile app closes its
///    comments, so reading and adding work for both statuses.
///  - The author of a new comment is always the authenticated user passed in, never something from the request body
///    (the request has no such member). The text is trimmed and must be 1..500 characters; the same limits as the
///    request DTO, repeated here because the service is also called directly.
///  - There is no edit or delete: the contract (<see cref="ICommentService"/>) has only list and add, and the
///    comments of a post are removed only by the database cascade with their post.
///  - A comment on someone else's post creates one Activity notification for that post's owner, in the same
///    SaveChanges, when the owner still has an account and has activity notifications enabled. The comment's author
///    is not notified about their own comment. Each comment is its own event (a second comment is a second
///    notification). A failed save stores neither row.
/// </summary>
public sealed class CommentService(
    ReunioDbContext db,
    PostMapper mapper,
    TimeProvider time,
    ILogger<CommentService> logger) : ICommentService
{
    // The same limits as the [Range] attribute of CursorQueryDto and the text limit of the request DTO.
    private const int MinLimit = 1;
    private const int MaxLimit = 50;

    public async Task<CursorPageDto<CommentDto>> GetAsync(
        Guid postId, CursorQueryDto paging, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paging);

        if (paging.Limit is < MinLimit or > MaxLimit)
        {
            throw new BadRequestException($"The limit must be between {MinLimit} and {MaxLimit}.");
        }

        var cursor = PageCursor.Decode(paging.Cursor);
        var limit = paging.Limit;

        await EnsurePostExistsAsync(postId, cancellationToken);

        var comments = db.Comments.AsNoTracking().Where(comment => comment.PostId == postId);

        if (cursor is { } position)
        {
            var (createdAt, id) = (position.Timestamp, position.Id);
            comments = comments.Where(comment =>
                comment.CreatedAt > createdAt || (comment.CreatedAt == createdAt && comment.Id.CompareTo(id) > 0));
        }

        // One query, one extra row to know whether there is a next page, and only the columns of the response
        // (no email, no notification preferences of the author).
        var rows = await comments
            .OrderBy(comment => comment.CreatedAt)
            .ThenBy(comment => comment.Id)
            .Select(comment => new CommentRow(
                comment.Id,
                comment.PostId,
                comment.Text,
                comment.CreatedAt,
                comment.AuthorId,
                comment.Author.DisplayName,
                comment.Author.ProfileImageBlobName,
                comment.Author.DeletedAt))
            .Take(limit + 1)
            .ToListAsync(cancellationToken);

        var page = rows.Take(limit).ToList();

        return new CursorPageDto<CommentDto>
        {
            Items = page.Select(ToDto).ToList(),
            NextCursor = rows.Count > limit
                ? new PageCursor(page[^1].CreatedAt, page[^1].Id).Encode()
                : null,
        };
    }

    public async Task<CommentDto> AddAsync(
        Guid userId, Guid postId, CreateCommentRequestDto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Existence first, then content: nothing is learned about a post that isn't there, and the 404 doesn't
        // depend on what was typed. The owner's preference comes along so notifying them costs no extra query.
        var target = await db.Posts
            .AsNoTracking()
            .Where(post => post.Id == postId)
            .Select(post => new
            {
                post.AuthorId,
                AuthorDeletedAt = post.Author.DeletedAt,
                post.Author.NotifyActivity,
            })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("The post was not found.");

        var text = ValidateText(request.Text);

        var author = await db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new { user.DisplayName, user.ProfileImageBlobName, user.DeletedAt })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new UnauthorizedException("The authenticated user was not found.");

        var createdAt = time.GetUtcNow();
        var comment = new Comment
        {
            PostId = postId,
            AuthorId = userId, // always the authenticated user, never a value from the request
            Text = text,
            CreatedAt = createdAt,
        };
        db.Comments.Add(comment);

        // One Activity row per comment that actually lands. Not the author's own comment, not a deleted owner,
        // and not an owner who turned activity notifications off. Same save as the comment, so neither can land alone.
        var notifiesOwner = target.AuthorId != userId && target.AuthorDeletedAt is null && target.NotifyActivity;
        Notification? activity = null;
        if (notifiesOwner)
        {
            activity = new Notification
            {
                RecipientId = target.AuthorId,
                Type = NotificationType.Activity,
                PostId = postId,
                CreatedAt = createdAt,
            };
            db.Notifications.Add(activity);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.Entry(comment).State = EntityState.Detached;
            if (activity is not null)
            {
                db.Entry(activity).State = EntityState.Detached;
            }

            // The post disappeared between the check and the insert (the foreign key rejected the row): it's a 404,
            // not a server error. Any other failure is not ours to hide.
            await EnsurePostExistsAsync(postId, CancellationToken.None);
            throw;
        }

        logger.LogInformation(
            "A comment was added. Post {PostId}, comment {CommentId}, activity notification {Notified}.",
            postId, comment.Id, activity is not null);

        return ToDto(new CommentRow(
            comment.Id,
            comment.PostId,
            comment.Text,
            comment.CreatedAt,
            userId,
            author.DisplayName,
            author.ProfileImageBlobName,
            author.DeletedAt));
    }

    // ---------- Helpers ----------

    private async Task EnsurePostExistsAsync(Guid postId, CancellationToken cancellationToken)
    {
        var exists = await db.Posts.AsNoTracking().AnyAsync(post => post.Id == postId, cancellationToken);
        if (!exists)
        {
            throw new NotFoundException("The post was not found.");
        }
    }

    private static string ValidateText(string? text)
    {
        var normalized = PostFormData.Normalize(text);

        if (normalized is null)
        {
            throw new BadRequestException("The comment can't be empty.");
        }

        if (normalized.Length > ValidationLimits.CommentText)
        {
            throw new BadRequestException(
                $"The comment can have at most {ValidationLimits.CommentText} characters.");
        }

        return normalized;
    }

    private CommentDto ToDto(CommentRow row) => new()
    {
        Id = row.Id,
        PostId = row.PostId,
        Text = row.Text,
        CreatedAt = row.CreatedAt,
        // The mapper owns the public view of a user (read URL of the photo, the deleted flag). Only the columns it
        // reads are filled in this throw-away, never-tracked instance.
        Author = mapper.ToUserSummary(new User
        {
            Id = row.AuthorId,
            DisplayName = row.AuthorDisplayName,
            ProfileImageBlobName = row.AuthorProfileImageBlobName,
            DeletedAt = row.AuthorDeletedAt,
        }),
    };

    private sealed record CommentRow(
        Guid Id,
        Guid PostId,
        string Text,
        DateTimeOffset CreatedAt,
        Guid AuthorId,
        string AuthorDisplayName,
        string? AuthorProfileImageBlobName,
        DateTimeOffset? AuthorDeletedAt);
}
