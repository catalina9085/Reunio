using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Reunio.Api.DTOs.Users;
using Reunio.Api.Services.Interfaces;

namespace Reunio.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/users/me")]
public class UsersController(IUserService users, ICurrentUserService currentUser) : ControllerBase
{
    /// <summary>Also the first call after sign-in: creates the user row if it doesn't exist.</summary>
    [HttpGet]
    public async Task<ActionResult<UserProfileDto>> GetProfile(CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await users.GetProfileAsync(userId, ct));
    }

    /// <summary>Edit Profile: display name and optional "profileImage" file part.</summary>
    [HttpPut]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<UserProfileDto>> UpdateProfile(
        [FromForm] UpdateProfileRequestDto request, IFormFile? profileImage, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await users.UpdateProfileAsync(userId, request, profileImage, ct));
    }

    /// <summary>Deletes the account by anonymizing it: personal data is removed, posts and comments stay.</summary>
    [HttpDelete]
    public async Task<IActionResult> DeleteAccount(CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        await users.DeleteAccountAsync(userId, ct);
        return NoContent();
    }
    [HttpPut("notification-preferences")]
    public async Task<ActionResult<NotificationPreferencesDto>> UpdateNotificationPreferences(
        [FromBody] NotificationPreferencesDto request, CancellationToken ct)
    {
        var userId = await currentUser.GetUserIdAsync(ct);
        return Ok(await users.UpdateNotificationPreferencesAsync(userId, request, ct));
    }
}
