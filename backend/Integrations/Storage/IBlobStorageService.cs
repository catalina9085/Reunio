namespace Reunio.Api.Integrations.Storage;

public enum BlobContainerKind
{
    /// <summary>Published post photos under posts/ and staged (draft) photos under drafts/.</summary>
    PostImages,

    ProfileImages
}

/// <summary>
/// Azure Blob Storage gateway. Everything is addressed by container kind + blob name; URLs are
/// only ever produced for responses and are never persisted. Blob operations and SQL
/// transactions are NOT atomic together, so callers must be idempotent and handle partial failure.
/// </summary>
public interface IBlobStorageService
{
    /// <summary>Uploads (overwrites) a blob. Content must already have been validated.</summary>
    Task UploadAsync(
        BlobContainerKind container, string blobName, Stream content, string contentType,
        CancellationToken cancellationToken);

    /// <summary>
    /// Server-side copy within the same account. Overwrites the destination, so repeating it after
    /// a failure is safe. Throws if the source doesn't exist.
    /// </summary>
    Task CopyAsync(
        BlobContainerKind container, string sourceBlobName, string destinationBlobName,
        CancellationToken cancellationToken);

    /// <summary>Deletes a blob. Succeeds silently if it doesn't exist.</summary>
    Task DeleteAsync(BlobContainerKind container, string blobName, CancellationToken cancellationToken);

    /// <summary>
    /// A URL the client (or the AI service) can read the blob from: a short-lived read-only SAS URL
    /// for private containers, or the plain URL for public ones. Generated per response, never stored.
    /// </summary>
    Uri GetReadUri(BlobContainerKind container, string blobName, TimeSpan lifetime);
}
