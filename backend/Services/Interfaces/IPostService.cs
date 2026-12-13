using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Posts;

namespace Reunio.Api.Services.Interfaces;

/// <remarks>
/// There is deliberately no permanent delete in v1: history is preserved and posts are marked Resolved.
/// </remarks>
public interface IPostService
{
    /// <summary>Active posts, newest first; cursor on (CreatedAt, Id).</summary>
    Task<CursorPageDto<PostSummaryDto>> GetFeedAsync(Guid userId, PostFeedQueryDto query, CancellationToken cancellationToken);

    Task<PostDetailsDto> GetDetailsAsync(Guid userId, Guid postId, CancellationToken cancellationToken);

    /// <summary>The user's own posts (active and resolved), newest first.</summary>
    Task<CursorPageDto<PostSummaryDto>> GetMyPostsAsync(Guid userId, CursorQueryDto paging, CancellationToken cancellationToken);

    /// <summary>Bookmarks, newest saved first; cursor on (SavedAt, PostId).</summary>
    Task<CursorPageDto<PostSummaryDto>> GetSavedPostsAsync(Guid userId, CursorQueryDto paging, CancellationToken cancellationToken);

    /// <summary>Author only (ForbiddenException otherwise). Validates with PostFormRules.ValidateCrossField against the stored post type.</summary>
    Task<PostDetailsDto> UpdateAsync(Guid userId, Guid postId, UpdatePostRequestDto request, CancellationToken cancellationToken);

    /// <summary>Author only. Sets Status = Resolved and ResolvedAt; the post leaves the feed, the map and future matching.</summary>
    Task ResolveAsync(Guid userId, Guid postId, CancellationToken cancellationToken);

    /// <summary>Idempotent: saving an already saved post is a no-op.</summary>
    Task SaveAsync(Guid userId, Guid postId, CancellationToken cancellationToken);

    Task UnsaveAsync(Guid userId, Guid postId, CancellationToken cancellationToken);

    /// <summary>
    /// Idempotent: reporting the same post twice is a no-op (not an error). Reporting your own post
    /// is rejected. Details are required for the Other reason. A unique-index violation from a
    /// concurrent duplicate is handled with DbUpdateException.IsUniqueConstraintViolation().
    /// </summary>
    Task ReportAsync(Guid userId, Guid postId, ReportPostRequestDto request, CancellationToken cancellationToken);
}
