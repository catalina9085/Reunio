using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.AI;

/// <summary>A suggested match. Always a suggestion, never a confirmed identification.</summary>
public class PostMatchDto
{
    public PostSummaryDto Post { get; set; } = null!;

    /// <summary>Coarse confidence instead of a misleading precise score.</summary>
    public MatchConfidence Confidence { get; set; }

    /// <summary>Short reasons written in the language of the request, e.g. "Same species", "Reported very close by".</summary>
    public List<string> Reasons { get; set; } = new();
}
