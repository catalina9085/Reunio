using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Reunio.Api.DTOs.Comments;
using Reunio.Api.DTOs.Common;
using Reunio.Api.Services.Interfaces;

namespace Reunio.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/posts/{postId:guid}/comments")]
public class CommentsController(ICommentService comments, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CursorPageDto<CommentDto>>> Get(
        Guid postId, [FromQuery] CursorQueryDto paging, CancellationToken ct)
        => Ok(await comments.GetAsync(postId, paging, ct));

    [HttpPost]
    public async Task<ActionResult<CommentDto>> Add(
        Guid postId, [FromBody] CreateCommentRequestDto request, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await comments.AddAsync(userId, postId, request, ct));
    }
}
