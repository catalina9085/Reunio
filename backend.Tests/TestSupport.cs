using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.Services.Validation;
using SkiaSharp;
using Reunio.Api.DTOs.Organizations;
using Reunio.Api.Integrations.AI;
using Reunio.Api.Integrations.Storage;
using Reunio.Api.Services.Interfaces;

namespace Reunio.Api.Tests;

/// <summary>A clock the tests can move forward (e.g. to make a ticket expire).</summary>
public sealed class TestTime : TimeProvider
{
    // Starts at the real "now" because ASP.NET Data Protection also checks ticket expiry against the real clock.
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan amount) => Now += amount;
}

/// <summary>Blob Storage in memory. Keys are the blob names (only the PostImages container is used by publishing).</summary>
public sealed class FakeBlobStorage : IBlobStorageService
{
    public ConcurrentDictionary<string, byte[]> Blobs { get; } = new();

    public bool FailUploads { get; set; }

    public Task UploadAsync(
        BlobContainerKind container, string blobName, Stream content, string contentType,
        CancellationToken cancellationToken)
    {
        if (FailUploads)
        {
            throw new IOException("Simulated storage outage.");
        }

        using var buffer = new MemoryStream();
        content.CopyTo(buffer);
        Blobs[blobName] = buffer.ToArray();
        return Task.CompletedTask;
    }

    public Task CopyAsync(
        BlobContainerKind container, string sourceBlobName, string destinationBlobName,
        CancellationToken cancellationToken)
    {
        Blobs[destinationBlobName] = Blobs[sourceBlobName];
        return Task.CompletedTask;
    }

    public Task DeleteAsync(BlobContainerKind container, string blobName, CancellationToken cancellationToken)
    {
        Blobs.TryRemove(blobName, out _);
        return Task.CompletedTask;
    }

    public Uri GetReadUri(BlobContainerKind container, string blobName, TimeSpan lifetime) =>
        new($"https://blobs.test/{container}/{blobName}");
}

/// <summary>An AI that returns whatever the test configured.</summary>
public sealed class FakeAIClient : IAIClient
{
    public AIAnalysisResult Result { get; set; } = new();

    public int Calls { get; private set; }

    public Task<AIAnalysisResult> AnalyzeAsync(AIAnalysisRequest request, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(Result);
    }
}

public sealed class FakeOrganizationService : IOrganizationService
{
    public Task<IReadOnlyList<OrganizationSummaryDto>> GetNearbyAsync(
        NearbyOrganizationsQueryDto query, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<OrganizationSummaryDto>>(Array.Empty<OrganizationSummaryDto>());

    public Task<OrganizationSummaryDto> GetAsync(Guid id, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

/// <summary>
/// One temporary LocalDB database per test class, created from the real EF model (so the CHECK constraints,
/// unique indexes and transactions behave like the real thing) and dropped afterwards.
/// </summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    private readonly string _connectionString =
        $"Server=(localdb)\\MSSQLLocalDB;Database=ReunioTests_{Guid.NewGuid():N};Trusted_Connection=True;TrustServerCertificate=True";

    /// <summary>For tests that build their own container or host on top of this database.</summary>
    public string ConnectionString => _connectionString;

    public ReunioDbContext NewContext() => NewContext([]);

    /// <summary>A context with EF interceptors, e.g. to run code in the middle of a SaveChanges.</summary>
    public ReunioDbContext NewContext(params IInterceptor[] interceptors) => new(
        new DbContextOptionsBuilder<ReunioDbContext>()
            // Same options as Program.cs, so the publish transaction runs inside the retrying execution strategy.
            .UseSqlServer(_connectionString, sql => sql.EnableRetryOnFailure())
            .AddInterceptors(interceptors)
            .Options);

    public async Task InitializeAsync()
    {
        await using var db = NewContext();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = NewContext();
        await db.Database.EnsureDeletedAsync();
    }
}

/// <summary>A host environment with a name and a content root, for code that only asks which environment it runs in.</summary>
public sealed class TestEnvironment(string environmentName, string contentRootPath) : Microsoft.Extensions.Hosting.IHostEnvironment
{
    public string EnvironmentName { get; set; } = environmentName;
    public string ApplicationName { get; set; } = "Reunio.Api.Tests";
    public string ContentRootPath { get; set; } = contentRootPath;
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
        new Microsoft.Extensions.FileProviders.NullFileProvider();
}

public static class TestFiles
{
    private static readonly ConcurrentDictionary<(string Format, int Seed), byte[]> Cache = new();

    /// <summary>A real JPEG whose pixels depend on <paramref name="seed"/>, so two seeds are different photos.</summary>
    public static byte[] Jpeg(int seed) => Cached("jpeg", seed, SKEncodedImageFormat.Jpeg);

    public static byte[] Png(int seed) => Cached("png", seed, SKEncodedImageFormat.Png);

    public static byte[] WebP(int seed) => Cached("webp", seed, SKEncodedImageFormat.Webp);

    public static IFormFile File(byte[] bytes) =>
        new FormFile(new MemoryStream(bytes), 0, bytes.Length, "photos", "photo");

    /// <summary>The bytes <see cref="PhotoRules"/> would store for this upload. One sanitizing pass.</summary>
    public static async Task<byte[]> SanitizedAsync(byte[] original)
    {
        var inspection = await PhotoRules.InspectAsync([File(original)], new StorageOptions(), CancellationToken.None);
        Assert.Empty(inspection.Errors);
        return Assert.Single(inspection.Photos).Bytes;
    }

    private static byte[] Cached(string format, int seed, SKEncodedImageFormat encoded) =>
        Cache.GetOrAdd((format, seed), _ => Encode(seed, encoded));

    private static byte[] Encode(int seed, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(24, 16);
        bitmap.Erase(ColorFor(seed));
        bitmap.SetPixel(0, 0, SKColors.White);
        bitmap.SetPixel(23, 15, new SKColor((byte)(seed * 17), (byte)(255 - (seed * 13)), 90));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = format switch
        {
            SKEncodedImageFormat.Jpeg => image.Encode(SKEncodedImageFormat.Jpeg, ImageSanitizer.LossyQuality),
            SKEncodedImageFormat.Png => image.Encode(SKEncodedImageFormat.Png, 100),
            SKEncodedImageFormat.Webp => image.Encode(SKEncodedImageFormat.Webp, ImageSanitizer.LossyQuality),
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };
        return data!.ToArray();
    }

    private static SKColor ColorFor(int seed)
    {
        var n = unchecked(seed * 1103515245 + 12345);
        return new SKColor(
            (byte)(40 + (n & 0x7F)),
            (byte)(30 + ((n >> 8) & 0x7F)),
            (byte)(20 + ((n >> 16) & 0x7F)));
    }
}

/// <summary>An upload that throws if anything opens it twice. PhotoRules must read each file once.</summary>
public sealed class OneShotFormFile : IFormFile
{
    private readonly byte[] _bytes;
    private int _opens;

    public OneShotFormFile(byte[] bytes, string fileName = "evil.exe", string contentType = "text/plain")
    {
        _bytes = bytes;
        FileName = fileName;
        ContentType = contentType;
        var headers = new HeaderDictionary();
        headers["Content-Type"] = contentType;
        Headers = headers;
    }

    public string ContentType { get; }

    public string ContentDisposition => string.Empty;

    public IHeaderDictionary Headers { get; }

    public long Length => _bytes.Length;

    public string Name => "photos";

    public string FileName { get; }

    public Stream OpenReadStream()
    {
        if (Interlocked.Increment(ref _opens) != 1)
        {
            throw new InvalidOperationException("The upload was opened more than once.");
        }

        return new MemoryStream(_bytes, writable: false);
    }

    public void CopyTo(Stream target) => OpenReadStream().CopyTo(target);

    public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default) =>
        OpenReadStream().CopyToAsync(target, cancellationToken);
}
