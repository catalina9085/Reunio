using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Reunio.Api.Common;
using Reunio.Api.DTOs.AI;
using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Services.Interfaces;

namespace Reunio.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/posts")]
public class PostsController(
    IPostService posts,
    IPostAnalysisService analysis,
    IPostPublishingService publishing,
    ICurrentUserService currentUser) : ControllerBase
{
    // ---------- Publish flow ----------

    /// <summary>Step 1: submit the form + photos ("photos" parts, at least one) for AI analysis. Publishes nothing; returns a signed ticket.</summary>
    [HttpPost("analyze")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(40 * 1024 * 1024)]
    public async Task<ActionResult<AnalyzePostResponseDto>> Analyze(
        [FromForm] AnalyzePostRequestDto request,
        [FromForm] List<IFormFile> photos,
        CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        var language = LanguagePreference.FromAcceptLanguage(Request.Headers.AcceptLanguage.ToString());
        return Ok(await analysis.AnalyzeAsync(userId, language, request, photos, ct));
    }

    /// <summary>
    /// Step 2 (analysis is optional): publish the form + photos ("photos" parts, at least one). The optional "ticket"
    /// is only honoured, to notify matched authors, when it describes exactly this form and these photos.
    /// Safe to repeat with the same publishId.
    /// </summary>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(40 * 1024 * 1024)]
    public async Task<ActionResult<PublishPostResponseDto>> Publish(
        [FromForm] PublishPostRequestDto request,
        [FromForm] List<IFormFile> photos,
        CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        var result = await publishing.PublishAsync(userId, request, photos, ct);
        return CreatedAtAction(nameof(GetDetails), new { id = result.PostId }, result);
    }

    // ---------- Lists ----------

    [HttpGet]
    public async Task<ActionResult<CursorPageDto<PostSummaryDto>>> GetFeed(
        [FromQuery] PostFeedQueryDto query, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await posts.GetFeedAsync(userId, query, ct));
    }

    [HttpGet("mine")]
    public async Task<ActionResult<CursorPageDto<PostSummaryDto>>> GetMine(
        [FromQuery] CursorQueryDto paging, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await posts.GetMyPostsAsync(userId, paging, ct));
    }

    [HttpGet("saved")]
    public async Task<ActionResult<CursorPageDto<PostSummaryDto>>> GetSaved(
        [FromQuery] CursorQueryDto paging, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await posts.GetSavedPostsAsync(userId, paging, ct));
    }

    // ---------- Single post ----------

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PostDetailsDto>> GetDetails(Guid id, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await posts.GetDetailsAsync(userId, id, ct));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<PostDetailsDto>> Update(
        Guid id, [FromBody] UpdatePostRequestDto request, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await posts.UpdateAsync(userId, id, request, ct));
    }

    [HttpPost("{id:guid}/resolve")]
    public async Task<IActionResult> Resolve(Guid id, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        await posts.ResolveAsync(userId, id, ct);
        return NoContent();
    }

    // ---------- Bookmark & moderation ----------

    [HttpPut("{id:guid}/save")]
    public async Task<IActionResult> Save(Guid id, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        await posts.SaveAsync(userId, id, ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}/save")]
    public async Task<IActionResult> Unsave(Guid id, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        await posts.UnsaveAsync(userId, id, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/report")]
    public async Task<IActionResult> Report(
        Guid id, [FromBody] ReportPostRequestDto request, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        await posts.ReportAsync(userId, id, request, ct);
        return NoContent();
    }
}
