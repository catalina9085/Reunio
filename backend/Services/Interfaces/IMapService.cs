using Reunio.Api.DTOs.Map;

namespace Reunio.Api.Services.Interfaces;

public interface IMapService
{
    Task<MapResponseDto> GetMarkersAsync(Guid userId, MapQueryDto query, CancellationToken cancellationToken);
}
