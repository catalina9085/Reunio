namespace Reunio.Api.Services.Analysis;

/// <summary>Issues and verifies analysis tickets. The ticket is the only trusted carrier of AI output between the two steps.</summary>
public interface IAnalysisTicketService
{
    /// <summary>Serializes, encrypts and signs the session, valid until <see cref="AnalysisSession.ExpiresAt"/>.</summary>
    string Issue(AnalysisSession session);

    /// <summary>
    /// Verifies signature, expiry and that the ticket belongs to <paramref name="userId"/>.
    /// Throws BadRequestException for anything invalid, without saying which check failed.
    /// </summary>
    AnalysisSession Read(string ticket, Guid userId);

    /// <summary>
    /// Same checks as <see cref="Read"/> (nothing is relaxed), but an unusable ticket (tampered, malformed,
    /// expired, another user's, foreign blob names) yields false instead of an exception. Used where a bad ticket
    /// must not stop the request, e.g. publishing, which then simply ignores the analysis.
    /// </summary>
    bool TryRead(string? ticket, Guid userId, out AnalysisSession? session);
}
