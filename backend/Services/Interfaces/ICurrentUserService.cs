namespace Reunio.Api.Services.Interfaces;

/// <summary>Resolves the signed-in user from the access token, creating the User row on first sign-in.</summary>
public interface ICurrentUserService
{
    Task<Guid> GetUserIdAsync(CancellationToken cancellationToken);
}
