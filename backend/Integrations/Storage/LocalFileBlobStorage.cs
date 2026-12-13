using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Reunio.Api.Configuration;
using Reunio.Api.Models;
using Reunio.Api.Services.Validation;

namespace Reunio.Api.Integrations.Storage;

/// <summary>
/// DEVELOPMENT-ONLY blob storage on the local disk, behind the same <see cref="IBlobStorageService"/> contract as
/// Azure Blob Storage: one folder per container under <see cref="LocalStorageOptions.RootPath"/>, blob names are
/// relative paths ("posts/{postId}/0.jpg", "drafts/{userId}/{analysisId}/0.jpg").
///
/// - Blob names are validated against a whitelist (no "..", no absolute paths, no drive or stream syntax, no
///   hidden or Windows-reserved names) AND the resolved path must stay inside the container folder.
/// - Uploads and copies are written to a temporary file in the same folder and then moved over the destination,
///   so a reader never sees half a file and repeating a failed call is safe (overwrites, like Azure).
/// - GetReadUri returns a short-lived, tamper-proof URL ("{origin}/dev-blobs/{token}", see LocalBlobEndpoints).
///   The token wraps container + blob name; no file system path ever leaves this class.
///
/// Not for production: no symlink handling, no quotas, single machine, and the read URLs rely on a Data Protection
/// key ring that is not persisted (they simply stop working after a restart, like any expired URL).
/// </summary>
public sealed class LocalFileBlobStorage : IBlobStorageService
{
    public const string ReadRoute = "/dev-blobs";

    private const string TokenPurpose = "Reunio.LocalBlobStorage.ReadUrl.v1";
    private const string TemporaryPrefix = ".upload-"; // blob segments can't start with '.', so no blob can collide
    private const string TemporarySuffix = ".tmp";

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly string _root;
    private readonly Dictionary<BlobContainerKind, string> _containerRoots;
    private readonly string? _publicBaseUrl;
    private readonly long _maxBlobBytes;
    private readonly ITimeLimitedDataProtector _protector;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public LocalFileBlobStorage(
        IOptions<LocalStorageOptions> local,
        IOptions<StorageOptions> storage,
        IDataProtectionProvider dataProtection,
        IHttpContextAccessor httpContextAccessor)
    {
        var rootPath = local.Value.RootPath;
        if (string.IsNullOrWhiteSpace(rootPath) || !Path.IsPathRooted(rootPath))
        {
            throw new InvalidOperationException("LocalStorage:RootPath must resolve to an absolute folder.");
        }

        _root = Path.GetFullPath(rootPath);
        _maxBlobBytes = storage.Value.MaxPhotoSizeBytes;
        _publicBaseUrl = string.IsNullOrWhiteSpace(local.Value.PublicBaseUrl)
            ? null
            : local.Value.PublicBaseUrl.Trim().TrimEnd('/');

        _containerRoots = new Dictionary<BlobContainerKind, string>
        {
            [BlobContainerKind.PostImages] = ContainerFolder(storage.Value.PostImagesContainer),
            [BlobContainerKind.ProfileImages] = ContainerFolder(storage.Value.ProfileImagesContainer),
        };

        if (_containerRoots.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != _containerRoots.Count)
        {
            throw new InvalidOperationException("The blob containers must have different names.");
        }

        _protector = dataProtection.CreateProtector(TokenPurpose).ToTimeLimitedDataProtector();
        _httpContextAccessor = httpContextAccessor;
    }

    // ---------- IBlobStorageService ----------

    public async Task UploadAsync(
        BlobContainerKind container, string blobName, Stream content, string contentType,
        CancellationToken cancellationToken)
    {
        var path = Resolve(container, blobName);
        ArgumentNullException.ThrowIfNull(content);

        if (!content.CanRead)
        {
            throw new ArgumentException("The content stream is not readable.", nameof(content));
        }

        if (string.IsNullOrWhiteSpace(contentType) || contentType.Length > ValidationLimits.ContentType)
        {
            throw new ArgumentException("A content type is required.", nameof(contentType));
        }

        await WriteAtomicallyAsync(path, content, cancellationToken);
    }

    public async Task CopyAsync(
        BlobContainerKind container, string sourceBlobName, string destinationBlobName,
        CancellationToken cancellationToken)
    {
        var source = Resolve(container, sourceBlobName);
        var destination = Resolve(container, destinationBlobName);

        FileStream stream;
        try
        {
            stream = OpenForRead(source);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new FileNotFoundException("The source blob does not exist.", exception);
        }

        await using (stream)
        {
            if (!string.Equals(source, destination, PathComparison))
            {
                await WriteAtomicallyAsync(destination, stream, cancellationToken);
            }
        }
    }

    public Task DeleteAsync(BlobContainerKind container, string blobName, CancellationToken cancellationToken)
    {
        var path = Resolve(container, blobName);
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            File.Delete(path); // no exception when only the file is missing
        }
        catch (DirectoryNotFoundException)
        {
            return Task.CompletedTask; // not even its folder exists: nothing to delete
        }

        PruneEmptyFolders(Path.GetDirectoryName(path)!, _containerRoots[container]);
        return Task.CompletedTask;
    }

    public Uri GetReadUri(BlobContainerKind container, string blobName, TimeSpan lifetime)
    {
        ValidateBlobName(blobName);

        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "The lifetime must be positive.");
        }

        var token = _protector.Protect($"{(int)container}|{blobName}", lifetime);
        return new Uri($"{ReadOrigin()}{ReadRoute}/{token}");
    }

    // ---------- Reading (used by the development endpoint and by tests) ----------

    /// <summary>Opens the blob for reading, or returns null when it doesn't exist.</summary>
    public Stream? OpenRead(BlobContainerKind container, string blobName)
    {
        var path = Resolve(container, blobName);

        try
        {
            return OpenForRead(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public bool Exists(BlobContainerKind container, string blobName) => File.Exists(Resolve(container, blobName));

    /// <summary>
    /// Opens the blob a read URL token points to. Null for a forged, malformed or expired token, and for a blob
    /// that doesn't exist: the caller can't tell these apart.
    /// </summary>
    public (Stream Content, string ContentType)? OpenReadByToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        string payload;
        try
        {
            payload = _protector.Unprotect(token, out _);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null; // tampered, expired or from another key ring
        }

        var separator = payload.IndexOf('|');
        if (separator <= 0
            || !int.TryParse(payload.AsSpan(0, separator), out var kind)
            || !Enum.IsDefined(typeof(BlobContainerKind), kind))
        {
            return null;
        }

        var blobName = payload[(separator + 1)..];
        var container = (BlobContainerKind)kind;

        Stream? content;
        try
        {
            content = OpenRead(container, blobName);
        }
        catch (ArgumentException)
        {
            return null;
        }

        return content is null ? null : (content, ContentTypeOf(blobName));
    }

    // ---------- Paths ----------

    /// <summary>The full path of a blob. Throws ArgumentException unless the name is safe AND stays inside the container.</summary>
    private string Resolve(BlobContainerKind container, string blobName)
    {
        ValidateBlobName(blobName);

        if (!_containerRoots.TryGetValue(container, out var containerRoot))
        {
            throw new ArgumentOutOfRangeException(nameof(container), "Unknown container.");
        }

        var full = Path.GetFullPath(Path.Combine(containerRoot, blobName.Replace('/', Path.DirectorySeparatorChar)));

        // Belt and braces: the whitelist already excludes every way out of the folder.
        if (!full.StartsWith(containerRoot + Path.DirectorySeparatorChar, PathComparison))
        {
            throw new ArgumentException("The blob name is outside the container.", nameof(blobName));
        }

        return full;
    }

    /// <summary>
    /// Segments of letters, digits, '.', '_' and '-', separated by single '/'. A segment starts with a letter or
    /// digit and doesn't end with '.', so there are no hidden files, "." / "..", empty segments, backslashes,
    /// drive letters, alternate data streams or control characters.
    /// </summary>
    private static void ValidateBlobName(string blobName)
    {
        if (string.IsNullOrWhiteSpace(blobName) || blobName.Length > ValidationLimits.BlobName)
        {
            throw new ArgumentException("The blob name is empty or too long.", nameof(blobName));
        }

        foreach (var segment in blobName.Split('/'))
        {
            if (!IsSafeSegment(segment))
            {
                throw new ArgumentException("The blob name contains an invalid segment.", nameof(blobName));
            }
        }
    }

    private static bool IsSafeSegment(string segment)
    {
        if (segment.Length == 0 || !char.IsAsciiLetterOrDigit(segment[0]) || segment[^1] == '.')
        {
            return false;
        }

        if (!segment.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-'))
        {
            return false;
        }

        var stem = segment.Contains('.') ? segment[..segment.IndexOf('.')] : segment;
        return !ReservedWindowsNames.Contains(stem);
    }

    private string ContainerFolder(string containerName)
    {
        if (!IsSafeSegment(containerName ?? string.Empty))
        {
            throw new InvalidOperationException("A blob container name is not a safe folder name.");
        }

        return Path.Combine(_root, containerName!);
    }

    private static string ContentTypeOf(string blobName) =>
        Path.GetExtension(blobName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => PhotoRules.Jpeg,
            ".png" => PhotoRules.Png,
            ".webp" => PhotoRules.WebP,
            _ => "application/octet-stream",
        };

    private string ReadOrigin()
    {
        if (_publicBaseUrl is not null)
        {
            return _publicBaseUrl;
        }

        var request = _httpContextAccessor.HttpContext?.Request
                      ?? throw new InvalidOperationException(
                          "A read URL needs a current request or LocalStorage:PublicBaseUrl.");

        return $"{request.Scheme}://{request.Host}{request.PathBase}";
    }

    // ---------- Files ----------

    // FileShare.Delete lets an upload replace a file somebody is still reading (Windows would refuse otherwise).
    private static FileStream OpenForRead(string path) => new(
        path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
        bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);

    /// <summary>Writes into a temporary file next to the destination, then moves it over the destination.</summary>
    private async Task WriteAtomicallyAsync(string destination, Stream source, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(destination)!;
        var temporary = Path.Combine(folder, $"{TemporaryPrefix}{Guid.NewGuid():N}{TemporarySuffix}");

        try
        {
            long total = 0;
            await using (var target = CreateTemporary(folder, temporary))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += read;
                    if (total > _maxBlobBytes)
                    {
                        throw new InvalidDataException(
                            $"The blob is larger than the {_maxBlobBytes} byte limit.");
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                await target.FlushAsync(cancellationToken);
            }

            if (total == 0)
            {
                throw new InvalidDataException("The blob is empty.");
            }

            await MoveOverAsync(temporary, destination, cancellationToken);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    /// <summary>
    /// Replaces the destination. On Windows two writers replacing the same file at the same moment can make one
    /// of them fail with a sharing violation; the last writer simply wins, so it is retried a few times.
    /// </summary>
    private static async Task MoveOverAsync(string temporary, string destination, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temporary, destination, overwrite: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && attempt < 8)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(10 * attempt), cancellationToken);
            }
        }
    }

    private static FileStream CreateTemporary(string folder, string path)
    {
        // A concurrent delete may prune the folder between creating it and creating the file: once more.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.CreateDirectory(folder);
                return new FileStream(
                    path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    bufferSize: 81920, FileOptions.Asynchronous);
            }
            catch (DirectoryNotFoundException) when (attempt == 0)
            {
            }
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort: a leftover ".upload-*.tmp" is never served (it is not a valid blob name).
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Removes folders left empty by a delete (e.g. a published analysis' staging folder), never the container itself.</summary>
    private static void PruneEmptyFolders(string folder, string containerRoot)
    {
        try
        {
            while (folder.Length > containerRoot.Length
                   && folder.StartsWith(containerRoot, PathComparison)
                   && Directory.Exists(folder)
                   && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
                folder = Path.GetDirectoryName(folder)!;
            }
        }
        catch (IOException)
        {
            // Another request is writing into it right now: leave it.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
