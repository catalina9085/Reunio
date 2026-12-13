using System.ComponentModel.DataAnnotations;
using Reunio.Api.Models;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.Posts;

/// <summary>
/// Edit Report. Type, status and photos can't be changed here (use the resolve endpoint).
/// The cross-field rules depend on the stored post type, so PostService validates them with
/// PostFormRules.ValidateCrossField against the existing post.
/// </summary>
public class UpdatePostRequestDto
{
    [Required]
    [EnumDataType(typeof(AnimalSpecies))]
    public AnimalSpecies? Species { get; set; }

    /// <summary>Lost posts only.</summary>
    [StringLength(ValidationLimits.AnimalName)]
    public string? AnimalName { get; set; }

    [StringLength(ValidationLimits.Breed)]
    public string? Breed { get; set; }

    [StringLength(ValidationLimits.IdentifyingDetails)]
    public string? IdentifyingDetails { get; set; }

    [StringLength(ValidationLimits.Description)]
    public string? Description { get; set; }

    [Required]
    [Range(-90, 90)]
    public double? Latitude { get; set; }

    [Required]
    [Range(-180, 180)]
    public double? Longitude { get; set; }

    [StringLength(ValidationLimits.LocationDescription)]
    public string? LocationDescription { get; set; }

    [Required]
    public DateTimeOffset? IncidentAt { get; set; }

    public bool IsLocationApproximate { get; set; }
}
