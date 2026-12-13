namespace Reunio.Api.Configuration;

/// <summary>Azure Blob Storage settings ("Storage" section).</summary>
public class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Connection string (use user-secrets locally) or leave empty and use AccountUrl with managed identity.</summary>
    public string? ConnectionString { get; set; }

    public string? AccountUrl { get; set; }

    public string PostImagesContainer { get; set; } = "post-images";

    public string ProfileImagesContainer { get; set; } = "profile-images";

    /// <summary>
    /// Photos uploaded during analysis but not yet published live under this prefix of the post
    /// images container. Configure an Azure lifecycle rule that deletes blobs under it after 1 day.
    /// </summary>
    public string DraftsPrefix { get; set; } = "drafts/";

    /// <summary>Published photos live under this prefix: {PostsPrefix}{postId}/{sortOrder}.{ext}.</summary>
    public string PostsPrefix { get; set; } = "posts/";

    /// <summary>Lifetime of generated read URLs (SAS) when the containers are private. Never stored.</summary>
    public int ReadUrlLifetimeMinutes { get; set; } = 15;

    public int MaxPhotosPerPost { get; set; } = 4;

    public long MaxPhotoSizeBytes { get; set; } = 8 * 1024 * 1024;
}
