namespace Reunio.Api.Models.Enums;

/// <summary>
/// How urgently a found animal may need veterinary attention, based on a photo.
/// This is an observation, never a medical diagnosis.
/// </summary>
public enum UrgencyLevel
{
    Low,
    Moderate,
    High
}
