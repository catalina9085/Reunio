namespace Reunio.Api.Models.Enums;

public enum NotificationType
{
    /// <summary>A newly published report may match one of the user's reports.</summary>
    PossibleMatch,

    /// <summary>A relevant change to the user's own report.</summary>
    ReportUpdate,

    /// <summary>Comments or other interactions on the user's report.</summary>
    Activity
}
