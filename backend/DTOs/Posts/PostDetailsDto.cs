namespace Reunio.Api.DTOs.Posts;

/// <summary>The full report shown on Report Details.</summary>
public class PostDetailsDto : PostSummaryDto
{
    public string? IdentifyingDetails { get; set; }

    public string? Description { get; set; }

    public List<PostImageDto> Images { get; set; } = new();

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    /// <summary>True when the current user is the author (shows Edit / Mark as resolved).</summary>
    public bool IsOwner { get; set; }

    public int CommentCount { get; set; }
}
