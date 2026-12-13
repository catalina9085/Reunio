using System.ComponentModel.DataAnnotations;
using Reunio.Api.DTOs.Common;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.Posts;

/// <summary>Query string of GET /api/posts. Only active posts, newest first, cursor-paged on (CreatedAt, Id).</summary>
public class PostFeedQueryDto : CursorQueryDto
{
    /// <summary>Matches animal name, species, breed, description and location.</summary>
    [StringLength(100)]
    public string? Search { get; set; }

    [EnumDataType(typeof(PostType))]
    public PostType? Type { get; set; }

    [EnumDataType(typeof(AnimalSpecies))]
    public AnimalSpecies? Species { get; set; }

    [EnumDataType(typeof(DatePeriod))]
    public DatePeriod? Period { get; set; }

    [StringLength(100)]
    public string? Location { get; set; }
}
