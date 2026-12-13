namespace Reunio.Api.Models.Entities;

/// <summary>
/// Metadata of a photo stored in Azure Blob Storage. The database never stores a URL:
/// read URLs (possibly short-lived SAS URLs) are generated when building responses.
/// </summary>
public class PostImage
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid PostId { get; set; }

    /// <summary>Opaque blob name, e.g. "posts/{postId}/0.jpg". Used to read, copy and delete the file.</summary>
    public string BlobName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    /// <summary>0 is the main image. Unique per post.</summary>
    public int SortOrder { get; set; }

    public Post Post { get; set; } = null!;
}
