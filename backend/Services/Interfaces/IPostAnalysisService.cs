using Microsoft.AspNetCore.Http;
using Reunio.Api.DTOs.AI;
using Reunio.Api.DTOs.Posts;

namespace Reunio.Api.Services.Interfaces;

/// <summary>
/// Step 1 of publishing. Validates the form and photos, stages the photos under drafts/, finds
/// candidates, calls the AI, validates its output and returns the results plus a signed ticket.
/// Writes nothing to SQL and notifies nobody.
/// </summary>
public interface IPostAnalysisService
{
    /// <param name="language">"ro" or "en": the language of AI-written free text.</param>
    Task<AnalyzePostResponseDto> AnalyzeAsync(
        Guid userId,
        string language,
        AnalyzePostRequestDto request,
        IReadOnlyList<IFormFile> photos,
        CancellationToken cancellationToken);
}
