using System.ComponentModel.DataAnnotations;
using Reunio.Api.Models;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services.Validation;

namespace Reunio.Api.DTOs.Posts;

/// <summary>
/// Step 1 of publishing: the report form, sent as multipart/form-data. Photos are separate file
/// parts named "photos" (at least one is required). Nothing is published and nobody is notified.
///
/// Required enums and numbers are nullable so an omitted value is a validation error instead of
/// silently becoming the enum's zero value. IncidentAt must carry a UTC offset (ISO 8601, e.g.
/// "2026-10-24T13:30:00Z" or "...+03:00"); an offset-less value would be read in the server's zone.
/// </summary>
public class AnalyzePostRequestDto : IValidatableObject
{
    [Required]
    [EnumDataType(typeof(PostType))]
    public PostType? Type { get; set; }

    [Required]
    [EnumDataType(typeof(AnimalSpecies))]
    public AnimalSpecies? Species { get; set; }

    /// <summary>Lost posts only.</summary>
    [StringLength(ValidationLimits.AnimalName)]
    public string? AnimalName { get; set; }

    [StringLength(ValidationLimits.Breed)]
    public string? Breed { get; set; }

    /// <summary>Colour, markings, collar, microchip, behaviour...</summary>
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

    /// <summary>Ask to hide the exact pin from other users.</summary>
    public bool IsLocationApproximate { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Missing required members are already reported by the attributes above.
        if (Type is null || Species is null || IncidentAt is null)
        {
            yield break;
        }

        var violations = PostFormRules.ValidateCrossField(
            Type.Value, Species.Value, AnimalName, IncidentAt.Value, DateTimeOffset.UtcNow);

        foreach (var violation in violations)
        {
            yield return new ValidationResult(violation.Message, [violation.Member]);
        }
    }
}
