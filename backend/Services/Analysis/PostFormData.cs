using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.Services.Analysis;

/// <summary>
/// The normalized, validated report form. A plain service-layer model (not an entity, not a DTO):
/// it travels inside the analysis ticket and is turned into a Post on publish.
/// </summary>
public sealed record PostFormData
{
    public PostType Type { get; init; }

    public AnimalSpecies Species { get; init; }

    public string? AnimalName { get; init; }

    public string? Breed { get; init; }

    public string? IdentifyingDetails { get; init; }

    public string? Description { get; init; }

    public double Latitude { get; init; }

    public double Longitude { get; init; }

    public string? LocationDescription { get; init; }

    /// <summary>Always UTC.</summary>
    public DateTimeOffset IncidentAt { get; init; }

    public bool IsLocationApproximate { get; init; }

    /// <summary>Builds the model from a request whose required members have been validated.</summary>
    public static PostFormData From(AnalyzePostRequestDto request) => new()
    {
        Type = request.Type ?? throw MissingMember(nameof(request.Type)),
        Species = request.Species ?? throw MissingMember(nameof(request.Species)),
        AnimalName = Normalize(request.AnimalName),
        Breed = Normalize(request.Breed),
        IdentifyingDetails = Normalize(request.IdentifyingDetails),
        Description = Normalize(request.Description),
        Latitude = request.Latitude ?? throw MissingMember(nameof(request.Latitude)),
        Longitude = request.Longitude ?? throw MissingMember(nameof(request.Longitude)),
        LocationDescription = Normalize(request.LocationDescription),
        IncidentAt = (request.IncidentAt ?? throw MissingMember(nameof(request.IncidentAt))).ToUniversalTime(),
        IsLocationApproximate = request.IsLocationApproximate,
    };

    /// <summary>Trims and turns blank text into null.</summary>
    public static string? Normalize(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static InvalidOperationException MissingMember(string name) =>
        new($"{name} must be validated before building the form.");
}
