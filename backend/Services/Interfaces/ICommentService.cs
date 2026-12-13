using Reunio.Api.DTOs.Comments;
using Reunio.Api.DTOs.Common;

namespace Reunio.Api.Services.Interfaces;

public interface ICommentService
{
    /// <summary>Chronological (oldest first); cursor on (CreatedAt, Id) "strictly after".</summary>
    Task<CursorPageDto<CommentDto>> GetAsync(Guid postId, CursorQueryDto paging, CancellationToken cancellationToken);

    Task<CommentDto> AddAsync(Guid userId, Guid postId, CreateCommentRequestDto request, CancellationToken cancellationToken);
}
