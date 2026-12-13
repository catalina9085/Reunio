namespace Reunio.Api.Configuration;

/// <summary>
/// Settings of the DEVELOPMENT-ONLY file based blob storage ("LocalStorage" section). Not used by any Azure
/// implementation. The container names, prefixes and size limits come from <see cref="StorageOptions"/>.
/// </summary>
public class LocalStorageOptions
{
    public const string SectionName = "LocalStorage";

    /// <summary>
    /// Folder that holds one sub-folder per container. A relative path is resolved against the content root
    /// (the backend folder), so the default lands in backend/App_Data/blobs, which is git-ignored.
    /// </summary>
    public string RootPath { get; set; } = Path.Combine("App_Data", "blobs");

    /// <summary>
    /// Origin used to build read URLs when there is no current request (e.g. "http://10.0.2.2:5000").
    /// Normally empty: the URL then uses the host the client reached the API on, which is what a phone or an
    /// emulator needs.
    /// </summary>
    public string? PublicBaseUrl { get; set; }
}
