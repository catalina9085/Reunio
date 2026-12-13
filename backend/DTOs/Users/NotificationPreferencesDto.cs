namespace Reunio.Api.DTOs.Users;

public class NotificationPreferencesDto
{
    public bool PossibleMatches { get; set; } = true;

    public bool ReportUpdates { get; set; } = true;

    public bool Activity { get; set; } = true;
}
