using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Reunio.Api.DTOs.Organizations;
using Reunio.Api.Services.Interfaces;

namespace Reunio.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/organizations")]
public class OrganizationsController(IOrganizationService organizations) : ControllerBase
{
    [HttpGet("nearby")]
    public async Task<ActionResult<IReadOnlyList<OrganizationSummaryDto>>> GetNearby(
        [FromQuery] NearbyOrganizationsQueryDto query, CancellationToken ct)
        => Ok(await organizations.GetNearbyAsync(query, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<OrganizationSummaryDto>> Get(Guid id, CancellationToken ct)
        => Ok(await organizations.GetAsync(id, ct));
}
