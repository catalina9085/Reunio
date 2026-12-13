using System.ComponentModel.DataAnnotations;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.Map;

/// <summary>The visible map area plus the active category and extra filters.</summary>
public class MapQueryDto : IValidatableObject
{
    [Range(-90, 90)]
    public double MinLatitude { get; set; }

    [Range(-90, 90)]
    public double MaxLatitude { get; set; }

    [Range(-180, 180)]
    public double MinLongitude { get; set; }

    [Range(-180, 180)]
    public double MaxLongitude { get; set; }

    public bool IncludeLost { get; set; } = true;

    public bool IncludeFound { get; set; } = true;

    public bool IncludeNgos { get; set; } = true;

    public bool IncludeClinics { get; set; } = true;

    [EnumDataType(typeof(AnimalSpecies))]
    public AnimalSpecies? Species { get; set; }

    [EnumDataType(typeof(DatePeriod))]
    public DatePeriod? Period { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MinLatitude >= MaxLatitude)
        {
            yield return new ValidationResult("MinLatitude must be less than MaxLatitude.", [nameof(MinLatitude)]);
        }

        if (MinLongitude >= MaxLongitude)
        {
            yield return new ValidationResult("MinLongitude must be less than MaxLongitude.", [nameof(MinLongitude)]);
        }
    }
}
