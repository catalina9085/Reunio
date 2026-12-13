using System.ComponentModel.DataAnnotations;
using Reunio.Api.Models;

namespace Reunio.Api.DTOs.Users;

/// <summary>Sent as multipart/form-data so the profile photo can be uploaded with it.</summary>
public class UpdateProfileRequestDto
{
    [Required]
    [StringLength(ValidationLimits.DisplayName, MinimumLength = ValidationLimits.DisplayNameMin)]
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Set to true to delete the current profile photo.</summary>
    public bool RemoveProfileImage { get; set; }
}
