using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Integrations.Storage;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services;
using Reunio.Api.Services.Analysis;
using Reunio.Api.Services.Mapping;
using DevelopmentAI = Reunio.Api.Integrations.AI.FakeAIClient;

namespace Reunio.Api.Tests;

/// <summary>
/// The REAL analyze and publish services with the development implementations (LocalFileBlobStorage in a temporary
/// folder, the development FakeAIClient) on a real LocalDB database: proves the development setup works without
/// Azure, and that the services survive the fake's untrusted output.
/// </summary>
public sealed class LocalDevelopmentPipelineTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IDisposable
{
    private const double Lon = 26.1025;

    // The database is shared by the tests of this class and candidates are found by location, so every test
    // works at its own spot, farther apart (3 degrees of latitude = 330 km) than the 150 km candidate radius.
    private static int s_nextSpot;
    private readonly double _lat = 10 + 3.0 * Interlocked.Increment(ref s_nextSpot);

    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "reunio-pipeline-tests-" + Guid.NewGuid().ToString("N"));
    private readonly TestTime _time = new();
    private readonly IOptions<MatchingOptions> _matching = Options.Create(new MatchingOptions());
    private readonly IOptions<StorageOptions> _storage = Options.Create(new StorageOptions());
    private readonly List<ReunioDbContext> _contexts = [];

    public void Dispose()
    {
        foreach (var context in _contexts)
        {
            context.Dispose();
        }

        if (Directory.Exists(_sandbox))
        {
            Directory.Delete(_sandbox, recursive: true);
        }
    }

    private sealed record Setup(
        LocalFileBlobStorage Blobs,
        AnalysisTicketService Tickets,
        PostAnalysisService Analyzer,
        PostPublishingService Publisher);

    private Setup NewSetup(FakeAIMode mode)
    {
        var blobs = new LocalFileBlobStorage(
            Options.Create(new LocalStorageOptions { RootPath = Path.Combine(_sandbox, "blobs"), PublicBaseUrl = "http://localhost:5000" }),
            _storage, new EphemeralDataProtectionProvider(), new HttpContextAccessor());
        var tickets = new AnalysisTicketService(
            new EphemeralDataProtectionProvider(), _storage, _time, NullLogger<AnalysisTicketService>.Instance);
        var ai = new DevelopmentAI(Options.Create(new FakeAIOptions { Mode = mode }), NullLogger<DevelopmentAI>.Instance);

        var analysisContext = database.NewContext();
        var publishContext = database.NewContext();
        _contexts.AddRange([analysisContext, publishContext]);

        return new Setup(
            blobs,
            tickets,
            new PostAnalysisService(
                analysisContext, ai, blobs, new FakeOrganizationService(), tickets, new PostMapper(blobs, _storage),
                _matching, _storage, _time, NullLogger<PostAnalysisService>.Instance),
            new PostPublishingService(
                publishContext, blobs, tickets, _matching, _storage, _time, NullLogger<PostPublishingService>.Instance));
    }

    private async Task<User> NewUserAsync()
    {
        await using var db = database.NewContext();
        var user = new User { ExternalUserId = $"ext-{Guid.NewGuid():N}", DisplayName = "Test user" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<List<Post>> SeedLostDogsAsync(User author, int count)
    {
        await using var db = database.NewContext();
        var posts = Enumerable.Range(0, count).Select(_ => new Post
        {
            AuthorId = author.Id,
            Type = PostType.Lost,
            Species = AnimalSpecies.Dog,
            AnimalName = "Existing",
            Latitude = _lat,
            Longitude = Lon,
            IncidentAt = _time.Now.AddDays(-1),
            Status = PostStatus.Active,
            CreatedAt = _time.Now,
            UpdatedAt = _time.Now,
        }).ToList();

        db.Posts.AddRange(posts);
        await db.SaveChangesAsync();
        return [.. posts.OrderBy(post => post.Id)];
    }

    private PublishPostRequestDto FoundReport() => new()
    {
        PublishId = Guid.NewGuid(),
        Type = PostType.Found,
        Species = AnimalSpecies.Dog,
        Breed = "Labrador",
        IdentifyingDetails = "Red collar",
        Description = "Found near the park",
        Latitude = _lat,
        Longitude = Lon,
        LocationDescription = "Central Park",
        IncidentAt = _time.Now.AddHours(-3),
        IsLocationApproximate = false,
    };

    private static AnalyzePostRequestDto AnalyzeRequestOf(PublishPostRequestDto report) => new()
    {
        Type = report.Type,
        Species = report.Species,
        AnimalName = report.AnimalName,
        Breed = report.Breed,
        IdentifyingDetails = report.IdentifyingDetails,
        Description = report.Description,
        Latitude = report.Latitude,
        Longitude = report.Longitude,
        LocationDescription = report.LocationDescription,
        IncidentAt = report.IncidentAt,
        IsLocationApproximate = report.IsLocationApproximate,
    };

    private static List<IFormFile> Photos(params int[] seeds) => seeds.Select(seed => TestFiles.File(TestFiles.Jpeg(seed))).ToList();

    [Fact]
    public async Task Analyze_then_publish_works_end_to_end_without_azure()
    {
        var setup = NewSetup(FakeAIMode.Deterministic);
        var owner = await NewUserAsync();
        var publisher = await NewUserAsync();
        var candidate = Assert.Single(await SeedLostDogsAsync(owner, 1));
        var report = FoundReport();

        var analysis = await setup.Analyzer.AnalyzeAsync(
            publisher.Id, "en", AnalyzeRequestOf(report), Photos(1, 2), CancellationToken.None);

        Assert.True(analysis.IsAiAvailable);
        var match = Assert.Single(analysis.Matches);
        Assert.Equal(candidate.Id, match.Post.Id);
        Assert.All(match.Reasons, reason => Assert.Contains("Fake AI", reason));
        Assert.Contains("Fake AI", Assert.Single(analysis.Analysis!.Observations));
        var staged = Directory.GetFiles(Path.Combine(_sandbox, "blobs"), "*", SearchOption.AllDirectories);
        Assert.Equal(2, staged.Length);
        Assert.All(staged, file => Assert.Contains($"{Path.DirectorySeparatorChar}drafts{Path.DirectorySeparatorChar}", file));

        report.Ticket = analysis.Ticket;
        var result = await setup.Publisher.PublishAsync(publisher.Id, report, Photos(1, 2), CancellationToken.None);

        Assert.True(result.AnalysisApplied);
        await using var db = database.NewContext();
        var notification = await db.Notifications.AsNoTracking().SingleAsync(n => n.PostId == result.PostId);
        Assert.Equal(owner.Id, notification.RecipientId);
        Assert.Equal(candidate.Id, notification.RelatedPostId);

        var finals = Directory.GetFiles(Path.Combine(_sandbox, "blobs"), "*", SearchOption.AllDirectories);
        Assert.Equal(2, finals.Length);
        Assert.All(finals, file => Assert.Contains($"{Path.DirectorySeparatorChar}posts{Path.DirectorySeparatorChar}", file));
        Assert.Equal(await TestFiles.SanitizedAsync(TestFiles.Jpeg(1)), await ReadAsync(setup.Blobs, $"posts/{result.PostId:N}/0.jpg"));
        Assert.Equal(await TestFiles.SanitizedAsync(TestFiles.Jpeg(2)), await ReadAsync(setup.Blobs, $"posts/{result.PostId:N}/1.jpg"));
        Assert.False(Directory.Exists(Path.Combine(_sandbox, "blobs", "post-images", "drafts"))); // staging folder cleaned up
    }

    [Fact]
    public async Task Analyze_and_publish_store_the_same_sanitized_bytes()
    {
        var setup = NewSetup(FakeAIMode.Deterministic);
        var publisher = await NewUserAsync();
        var original = TestImageMetadata.WithGps(TestFiles.Jpeg(8));
        var report = FoundReport();

        var analysis = await setup.Analyzer.AnalyzeAsync(
            publisher.Id, "en", AnalyzeRequestOf(report), [new OneShotFormFile(original)], CancellationToken.None);

        var stagedPath = Assert.Single(Directory.GetFiles(Path.Combine(_sandbox, "blobs"), "*", SearchOption.AllDirectories));
        var staged = await File.ReadAllBytesAsync(stagedPath);
        var expected = await TestFiles.SanitizedAsync(original);
        Assert.Equal(expected, staged);
        Assert.True(staged.AsSpan().IndexOf("Exif\0\0"u8) < 0);

        Assert.True(setup.Tickets.TryRead(analysis.Ticket, publisher.Id, out var session));
        var fingerprinted = Assert.Single(session!.Photos);
        Assert.Equal(expected.LongLength, fingerprinted.Length);
        Assert.Equal(
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(expected)),
            fingerprinted.Sha256);

        report.Ticket = analysis.Ticket;
        var result = await setup.Publisher.PublishAsync(
            publisher.Id, report, [new OneShotFormFile(original)], CancellationToken.None);

        Assert.True(result.AnalysisApplied);
        Assert.Equal(expected, await ReadAsync(setup.Blobs, $"posts/{result.PostId:N}/0.jpg"));
    }

    [Fact]
    public async Task An_ai_outage_does_not_stop_the_analysis()
    {
        var setup = NewSetup(FakeAIMode.Unavailable);
        var user = await NewUserAsync();
        await SeedLostDogsAsync(await NewUserAsync(), 1);

        var analysis = await setup.Analyzer.AnalyzeAsync(
            user.Id, "en", AnalyzeRequestOf(FoundReport()), Photos(1), CancellationToken.None);

        Assert.False(analysis.IsAiAvailable);
        Assert.Empty(analysis.Matches);
        Assert.False(string.IsNullOrEmpty(analysis.Ticket)); // the report can still be published
    }

    [Fact]
    public async Task An_empty_ai_result_gives_no_matches_and_no_condition()
    {
        var setup = NewSetup(FakeAIMode.Empty);
        var user = await NewUserAsync();
        await SeedLostDogsAsync(await NewUserAsync(), 2);

        var analysis = await setup.Analyzer.AnalyzeAsync(
            user.Id, "en", AnalyzeRequestOf(FoundReport()), Photos(1), CancellationToken.None);

        Assert.True(analysis.IsAiAvailable);
        Assert.Empty(analysis.Matches);
        Assert.True(analysis.Analysis is null || analysis.Analysis.Observations.Count == 0);
    }

    [Fact]
    public async Task Untrusted_ai_output_is_sanitized_before_anything_reaches_the_client_or_the_ticket()
    {
        var setup = NewSetup(FakeAIMode.Untrusted);
        var user = await NewUserAsync();
        var candidates = await SeedLostDogsAsync(await NewUserAsync(), 3);

        var analysis = await setup.Analyzer.AnalyzeAsync(
            user.Id, "en", AnalyzeRequestOf(FoundReport()), Photos(1), CancellationToken.None);

        // Of everything the fake returned only the first candidate survives: the invented id is dropped, NaN and
        // negative scores are dropped, the duplicate collapses into the better of its two scores, 7.5 becomes 1.0.
        var match = Assert.Single(analysis.Matches);
        Assert.Equal(candidates[0].Id, match.Post.Id);
        Assert.Equal(MatchConfidence.Likely, match.Confidence);

        // Texts are cut and blanks removed: 5000 x's -> 200, the blank is skipped, three reasons at most.
        Assert.Equal(3, match.Reasons.Count);
        Assert.Equal(200, match.Reasons[0].Length);
        Assert.All(match.Reasons, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));

        Assert.NotNull(analysis.Analysis);
        Assert.True(analysis.Analysis.Observations.Count <= 8);
        Assert.All(analysis.Analysis.Observations, text => Assert.InRange(text.Length, 1, 300));
        Assert.True(analysis.Analysis.CareRecommendation!.Length <= 1000);
        Assert.Null(analysis.Analysis.Urgency); // an undefined enum value is not passed on

        // The ticket only carries ids the backend itself sent.
        Assert.True(setup.Tickets.TryRead(analysis.Ticket, user.Id, out var session));
        var ticketed = Assert.Single(session!.Candidates);
        Assert.Equal(candidates[0].Id, ticketed.PostId);
        Assert.InRange(ticketed.Score, 0.0, 1.0);
    }

    private static async Task<byte[]> ReadAsync(LocalFileBlobStorage blobs, string name)
    {
        await using var stream = blobs.OpenRead(BlobContainerKind.PostImages, name);
        Assert.NotNull(stream);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }
}
