using Reunio.Api.Models.Enums;
using Reunio.Api.Services.Analysis;

namespace Reunio.Api.Services.Validation;

public readonly record struct RuleViolation(string Member, string Message);

/// <summary>
/// Business rules for a report form, shared by the request DTOs, the analyze step, the publish
/// step (which re-checks what came out of the ticket) and the edit endpoint.
/// </summary>
public static class PostFormRules
{
    /// <summary>Small allowance for the phone's clock being slightly ahead of the server's.</summary>
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(2);

    /// <summary>Everything: enum and coordinate integrity plus the cross-field rules.</summary>
    public static IReadOnlyList<RuleViolation> Validate(PostFormData form, DateTimeOffset now)
    {
        var violations = new List<RuleViolation>();

        if (!Enum.IsDefined(form.Type))
        {
            violations.Add(new(nameof(form.Type), "The post type is not valid."));
        }

        if (!Enum.IsDefined(form.Species))
        {
            violations.Add(new(nameof(form.Species), "The species is not valid."));
        }

        if (!double.IsFinite(form.Latitude) || form.Latitude is < -90 or > 90)
        {
            violations.Add(new(nameof(form.Latitude), "The latitude must be between -90 and 90."));
        }

        if (!double.IsFinite(form.Longitude) || form.Longitude is < -180 or > 180)
        {
            violations.Add(new(nameof(form.Longitude), "The longitude must be between -180 and 180."));
        }

        violations.AddRange(ValidateCrossField(form.Type, form.Species, form.AnimalName, form.IncidentAt, now));
        return violations;
    }

    /// <summary>The rules that can't be expressed as single-property attributes.</summary>
    public static IReadOnlyList<RuleViolation> ValidateCrossField(
        PostType type, AnimalSpecies species, string? animalName, DateTimeOffset incidentAt, DateTimeOffset now)
    {
        var violations = new List<RuleViolation>();

        if (type == PostType.Lost && species == AnimalSpecies.Unknown)
        {
            violations.Add(new(nameof(PostFormData.Species), "The species must be specified for a lost animal."));
        }

        if (type == PostType.Found && !string.IsNullOrWhiteSpace(animalName))
        {
            violations.Add(new(nameof(PostFormData.AnimalName), "A found animal can't have a name."));
        }

        if (incidentAt > now + FutureTolerance)
        {
            violations.Add(new(nameof(PostFormData.IncidentAt), "The date and time can't be in the future."));
        }

        return violations;
    }

    /// <summary>Unknown acts as a wildcard (only Found posts can have it).</summary>
    public static bool AreSpeciesCompatible(AnimalSpecies a, AnimalSpecies b) =>
        a == b || a == AnimalSpecies.Unknown || b == AnimalSpecies.Unknown;

    public static PostType Opposite(PostType type) => type == PostType.Lost ? PostType.Found : PostType.Lost;
}
