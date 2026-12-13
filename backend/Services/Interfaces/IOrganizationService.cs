using Reunio.Api.DTOs.Organizations;

namespace Reunio.Api.Services.Interfaces;

public interface IOrganizationService
{
    Task<IReadOnlyList<OrganizationSummaryDto>> GetNearbyAsync(NearbyOrganizationsQueryDto query, CancellationToken cancellationToken);

    Task<OrganizationSummaryDto> GetAsync(Guid id, CancellationToken cancellationToken);
}
