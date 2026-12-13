using Microsoft.AspNetCore.Http;
using Reunio.Api.DTOs.Posts;

namespace Reunio.Api.Services.Interfaces;

/// <summary>
/// Publishes a report. The AI analysis is optional: the Post, its photos and its validated notifications
/// are always built from the form and photos in the request itself. The optional analysis ticket is only
/// used (to notify the owners of matching reports) when it is valid, belongs to the user and describes
/// exactly this form and these photos. Otherwise the report is still published, without matching notifications.
/// Repeating the request with the same PublishId returns the already published post.
/// </summary>
public interface IPostPublishingService
{
    Task<PublishPostResponseDto> PublishAsync(
        Guid userId,
        PublishPostRequestDto request,
        IReadOnlyList<IFormFile> photos,
        CancellationToken cancellationToken);
}
