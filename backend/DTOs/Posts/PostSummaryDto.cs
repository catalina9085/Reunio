using Reunio.Api.DTOs.Users;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.Posts;

/// <summary>Everything the shared ReportCard needs (feed, map preview, My Reports, Saved, AI matches).</summary>
public class PostSummaryDto
{
    public Guid Id { get; set; }

    public PostType Type { get; set; }

    public PostStatus Status { get; set; }

    public AnimalSpecies Species { get; set; }

    /// <summary>Lost posts only.</summary>
    public string? AnimalName { get; set; }

    public string? Breed { get; set; }

    /// <summary>Truncated description. The full text is only on the details screen.</summary>
    public string ShortDescription { get; set; } = string.Empty;

    public string? LocationDescription { get; set; }

    /// <summary>The exact coordinates the author selected. They are not rounded or shifted.</summary>
    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public bool IsLocationApproximate { get; set; }

    public DateTimeOffset IncidentAt { get; set; }

    /// <summary>Read URL of the main photo, generated for this response.</summary>
    public string? MainImageUrl { get; set; }

    public UserSummaryDto Author { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Whether the current user bookmarked this post.</summary>
    public bool IsSaved { get; set; }
}
