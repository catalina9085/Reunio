using System.ComponentModel.DataAnnotations;
using Reunio.Api.Models;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.DTOs.Posts;

/// <summary>The "Report post" action in the overflow menu.</summary>
public class ReportPostRequestDto : IValidatableObject
{
    [Required]
    [EnumDataType(typeof(ReportReason))]
    public ReportReason? Reason { get; set; }

    /// <summary>Required when the reason is Other.</summary>
    [StringLength(ValidationLimits.ReportDetails)]
    public string? Details { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Reason == ReportReason.Other && string.IsNullOrWhiteSpace(Details))
        {
            yield return new ValidationResult("Please describe the problem.", [nameof(Details)]);
        }
    }
}
