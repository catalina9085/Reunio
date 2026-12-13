namespace Reunio.Api.Models.Entities;

/// <summary>
/// Proof that an analysis ticket was used by a publication. The ticket itself is stateless (Data Protection),
/// so "single use" has to live in SQL: the primary key is the analysis id, which makes "claim this ticket" an
/// atomic insert that only one publication can win, across restarts and across API instances.
///
/// The row is written in the SAME transaction as the Post it belongs to, so a claim exists if and only if its
/// post was published with the analysis applied. That is also how a retry of the same publish learns that the
/// analysis was applied (see PostPublishingService).
/// </summary>
public class AnalysisTicketClaim
{
    /// <summary>The ticket's AnalysisId (read from the protected ticket, never from the request).</summary>
    public Guid AnalysisId { get; set; }

    /// <summary>The post (= PublishId) that used the analysis. One claim per post.</summary>
    public Guid PostId { get; set; }

    public DateTimeOffset ClaimedAt { get; set; }

    /// <summary>When the ticket itself expires. After this moment the row is useless and may be deleted by a future cleanup.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    public Post Post { get; set; } = null!;
}
