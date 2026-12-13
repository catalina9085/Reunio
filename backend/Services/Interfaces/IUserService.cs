using Microsoft.AspNetCore.Http;
using Reunio.Api.DTOs.Users;

namespace Reunio.Api.Services.Interfaces;

public interface IUserService
{
    Task<UserProfileDto> GetProfileAsync(Guid userId, CancellationToken cancellationToken);

    Task<UserProfileDto> UpdateProfileAsync(Guid userId, UpdateProfileRequestDto request, IFormFile? profileImage, CancellationToken cancellationToken);

    Task<NotificationPreferencesDto> UpdateNotificationPreferencesAsync(Guid userId, NotificationPreferencesDto request, CancellationToken cancellationToken);

    /// <summary>
    /// Account deletion by anonymization: calls User.Anonymize, deletes the profile blob (best effort),
    /// the user's saved posts and notifications. Posts and comments stay with the anonymized author.
    /// The user row is never hard-deleted.
    /// </summary>
    Task DeleteAccountAsync(Guid userId, CancellationToken cancellationToken);
}
