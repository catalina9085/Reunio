namespace Reunio.Api.Services.Analysis;

/// <summary>
/// The temporary state between "analyze" and "publish". It is NOT an EF entity and is never
/// written to SQL: it is serialized into a signed, encrypted, time-limited ticket (Data Protection).
/// Only what publishing needs is kept; AI reasons and the condition report are not.
/// </summary>
public sealed record AnalysisSession
{
    /// <summary>Identifies this analysis and its staging folder (drafts/{userId}/{analysisId}/). It is NOT the Post id any more: the client chooses the post id when it publishes.</summary>
    public Guid AnalysisId { get; init; }

    /// <summary>The local user the analysis belongs to; a ticket can only be used by this user.</summary>
    public Guid UserId { get; init; }

    public DateTimeOffset IssuedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public PostFormData Form { get; init; } = null!;

    /// <summary>Photos uploaded under drafts/{userId}/{analysisId}/.</summary>
    public IReadOnlyList<StagedPhoto> Photos { get; init; } = Array.Empty<StagedPhoto>();

    /// <summary>The matches that were shown to the user, as returned by the AI and validated on analyze.</summary>
    public IReadOnlyList<AnalysisCandidate> Candidates { get; init; } = Array.Empty<AnalysisCandidate>();

    /// <summary>
    /// True only when the report being published is EXACTLY the one that was analyzed: the same
    /// normalized form (every field, compared by value) and the same photos, in the same order, with
    /// the same content type, size and SHA-256. Anything else means the candidates are stale.
    /// </summary>
    public bool DescribesExactly(PostFormData form, IReadOnlyList<PhotoFingerprint> photos)
    {
        // PostFormData is a record: == compares every property, so a field added later is compared automatically.
        if (Form != form || Photos.Count != photos.Count)
        {
            return false;
        }

        var staged = Photos.OrderBy(photo => photo.SortOrder).ToList();

        for (var index = 0; index < staged.Count; index++)
        {
            var analyzed = staged[index];
            var current = photos[index];

            if (analyzed.SortOrder != index
                || analyzed.ContentType != current.ContentType
                || analyzed.Length != current.Length
                || !string.Equals(analyzed.Sha256, current.Sha256, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>What identifies a photo's content: type (from its file signature), size and a SHA-256 of its bytes (lowercase hex).</summary>
public sealed record PhotoFingerprint(string ContentType, long Length, string Sha256);

/// <summary>An analyzed photo: where it is staged, plus the fingerprint of its content (used to prove the published photos are the same).</summary>
public sealed record StagedPhoto(string BlobName, string ContentType, int SortOrder, long Length, string Sha256);

/// <summary>An existing post suggested by the AI. The score stays server-side; it's only used to apply the notification threshold.</summary>
public sealed record AnalysisCandidate(Guid PostId, double Score);
