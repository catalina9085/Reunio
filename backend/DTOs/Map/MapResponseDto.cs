using Reunio.Api.DTOs.Organizations;
using Reunio.Api.DTOs.Posts;

namespace Reunio.Api.DTOs.Map;

/// <summary>Markers for the visible area. Clustering is done on the client; the server caps the result size.</summary>
public class MapResponseDto
{
    public List<PostSummaryDto> Posts { get; set; } = new();

    public List<OrganizationSummaryDto> Organizations { get; set; } = new();
}
