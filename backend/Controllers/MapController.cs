using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Reunio.Api.DTOs.Map;
using Reunio.Api.Services.Interfaces;

namespace Reunio.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/map")]
public class MapController(IMapService map, ICurrentUserService currentUser) : ControllerBase
{
    /// <summary>Markers (reports and organizations) inside the visible map area.</summary>
    [HttpGet]
    public async Task<ActionResult<MapResponseDto>> Get([FromQuery] MapQueryDto query, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await map.GetMarkersAsync(userId, query, ct));
    }
}
