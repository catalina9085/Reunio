using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.Posts;

public class PublishPostResponseDto
{
    public Guid PostId { get; set; }

    public PostType Type { get; set; }

    public PostStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// True only when this post was published with its AI analysis actually applied (the ticket was valid, matched
    /// exactly and was claimed by this post). A retry of the same publish returns the same value as the original.
    /// </summary>
    public bool AnalysisApplied { get; set; }
}
