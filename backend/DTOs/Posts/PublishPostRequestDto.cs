using System.ComponentModel.DataAnnotations;

namespace Reunio.Api.DTOs.Posts;

/// <summary>
/// Publishes a report. Sent as multipart/form-data: the SAME form fields as the analyze step (inherited, so the
/// two can't drift apart and share the same validation) plus the photos as "photos" parts (at least one).
///
/// The report is always built from what is in THIS request. The AI analysis is optional:
/// the optional <see cref="Ticket"/> is only a claim ("these were analyzed") that the server checks against this
/// request. If it is missing, invalid, expired, someone else's or doesn't describe exactly this form and these
/// photos, it is ignored: the report is still published, just without AI match notifications.
/// </summary>
public class PublishPostRequestDto : AnalyzePostRequestDto
{
    /// <summary>
    /// Chosen by the client (a new GUID per publish attempt) and reused when retrying the same attempt. It becomes the
    /// post id, so repeating the request returns the already published post instead of creating a second one.
    /// </summary>
    [Required]
    public Guid? PublishId { get; set; }

    /// <summary>
    /// Optional ticket from POST /api/posts/analyze. Opaque, signed, encrypted, time-limited and bound to the user.
    /// The candidates inside it are only used when it describes exactly the form and photos in this request.
    /// </summary>
    [StringLength(16384)]
    public string? Ticket { get; set; }
}
