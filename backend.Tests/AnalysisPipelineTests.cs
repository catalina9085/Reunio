using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.Data.Seeding;
using Reunio.Api.DTOs.AI;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services;
using Reunio.Api.Services.Analysis;
using Reunio.Api.Integrations.AI;
using Reunio.Api.Services.Interfaces;
using DevelopmentAI = Reunio.Api.Integrations.AI.FakeAIClient;

namespace Reunio.Api.Tests;

/// <summary>
/// The analysis pipeline built the way the application builds it: the REAL registrations
/// (<see cref="ServiceRegistration"/>, strict container validation), the development FakeAIClient, the
/// LocalFileBlobStorage in a temporary folder, the real OrganizationService with the development seed data, and a
/// real LocalDB database. Nothing is faked and no Azure service is involved.
/// Everything a test creates (users, posts, notifications, photos, seeded organizations) is removed afterwards.
/// </summary>
public sealed class AnalysisPipelineTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private const double BucharestLat = 44.4268, BucharestLon = 26.1025;
    private const double DeltaLat = 45.0, DeltaLon = 29.0; // nothing within 90 km (see OrganizationSeedData)

    private static readonly Guid[] BucharestOrganizationsNearestFirst =
    [
        OrganizationSeedData.IdOf(8), OrganizationSeedData.IdOf(3), OrganizationSeedData.IdOf(13), OrganizationSeedData.IdOf(14),
    ];

    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "reunio-analysis-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<Guid> _users = [];
    private ServiceProvider? _provider;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_sandbox);
        await using var db = database.NewContext();
        await DevelopmentDataSeeder.SeedOrganizationsAsync(db, CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        await using (var db = database.NewContext())
        {
            var users = _users.ToList();
            await db.Notifications.Where(notification => users.Contains(notification.RecipientId)).ExecuteDeleteAsync();
            await db.Posts.Where(post => users.Contains(post.AuthorId)).ExecuteDeleteAsync(); // images, claims cascade
            await db.Users.Where(user => users.Contains(user.Id)).ExecuteDeleteAsync();

            var seeded = OrganizationSeedData.Create().Select(organization => organization.Id).ToList();
            await db.Organizations.Where(organization => seeded.Contains(organization.Id)).ExecuteDeleteAsync();
        }

        if (Directory.Exists(_sandbox))
        {
            Directory.Delete(_sandbox, recursive: true);
        }
    }

    // ---------- Helpers ----------

    /// <summary>The application's container for Development (what Program.cs builds), on the test database.</summary>
    private ServiceProvider Build(FakeAIMode mode = FakeAIMode.Deterministic, params (string Key, string Value)[] settings)
        => Build(mode, ai: null, interceptor: null, settings);

    private ServiceProvider Build(
        FakeAIMode mode, IAIClient? ai, IInterceptor? interceptor, params (string Key, string Value)[] settings)
    {
        var values = new Dictionary<string, string?>
        {
            ["LocalStorage:RootPath"] = Path.Combine(_sandbox, "blobs"),
            ["LocalStorage:PublicBaseUrl"] = "http://localhost:5000",
            ["FakeAI:Mode"] = mode.ToString(),
        };
        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var environment = new TestEnvironment(Environments.Development, _sandbox);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(environment);
        services.AddDbContext<ReunioDbContext>(options =>
        {
            options.UseSqlServer(database.ConnectionString, sql => sql.EnableRetryOnFailure());
            if (interceptor is not null)
            {
                options.AddInterceptors(interceptor);
            }
        });
        services.AddReunioApplicationServices(configuration);
        services.AddReunioIntegrations(configuration, environment);
        // Keys in memory instead of the user's profile folder.
        services.Replace(ServiceDescriptor.Singleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider()));
        if (ai is not null)
        {
            services.Replace(ServiceDescriptor.Singleton<IAIClient>(ai));
        }

        _provider?.Dispose();
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        return _provider;
    }

    private async Task<AnalyzePostResponseDto> AnalyzeAsync(
        ServiceProvider provider, Guid userId, AnalyzePostRequestDto request, params int[] photoSeeds)
    {
        using var scope = provider.CreateScope();
        var photos = photoSeeds.Select(seed => TestFiles.File(TestFiles.Jpeg(seed))).ToList();
        return await scope.ServiceProvider.GetRequiredService<IPostAnalysisService>()
            .AnalyzeAsync(userId, "en", request, photos, CancellationToken.None);
    }

    private async Task<User> NewUserAsync()
    {
        await using var db = database.NewContext();
        var user = new User { ExternalUserId = $"ext-{Guid.NewGuid():N}", DisplayName = "Test user" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        _users.Add(user.Id);
        return user;
    }

    private async Task<Post> AddPostAsync(
        User author, PostType type, AnimalSpecies species, string? breed = null,
        double? latitude = null, double? longitude = null, PostStatus status = PostStatus.Active,
        DateTimeOffset? createdAt = null)
    {
        var created = createdAt ?? DateTimeOffset.UtcNow;
        var post = new Post
        {
            AuthorId = author.Id,
            Type = type,
            Species = species,
            AnimalName = type == PostType.Lost ? "Existing" : null,
            Breed = breed,
            Latitude = latitude ?? BucharestLat,
            Longitude = longitude ?? BucharestLon,
            IncidentAt = created.AddDays(-1),
            Status = status,
            ResolvedAt = status == PostStatus.Resolved ? created : null,
            CreatedAt = created,
            UpdatedAt = created,
        };

        await using var db = database.NewContext();
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post;
    }

    private static AnalyzePostRequestDto FoundDogAt(double latitude, double longitude, string? breed = "Labrador") => new()
    {
        Type = PostType.Found,
        Species = AnimalSpecies.Dog,
        Breed = breed,
        IdentifyingDetails = "Red collar",
        Description = "Found near the park",
        Latitude = latitude,
        Longitude = longitude,
        LocationDescription = "Central Park",
        IncidentAt = DateTimeOffset.UtcNow.AddHours(-3),
    };

    private static AnalyzePostRequestDto LostDogAt(double latitude, double longitude) => new()
    {
        Type = PostType.Lost,
        Species = AnimalSpecies.Dog,
        AnimalName = "Rex",
        Breed = "Labrador",
        Latitude = latitude,
        Longitude = longitude,
        IncidentAt = DateTimeOffset.UtcNow.AddHours(-3),
    };

    private IReadOnlyList<Guid> TicketCandidates(ServiceProvider provider, string ticket, Guid userId)
    {
        var tickets = provider.GetRequiredService<IAnalysisTicketService>();
        Assert.True(tickets.TryRead(ticket, userId, out var session));
        return session!.Candidates.Select(candidate => candidate.PostId).ToList();
    }

    private string[] StagedFiles() =>
        Directory.Exists(Path.Combine(_sandbox, "blobs"))
            ? Directory.GetFiles(Path.Combine(_sandbox, "blobs"), "*", SearchOption.AllDirectories)
            : [];

    // ---------- Dependency injection ----------

    [Fact]
    public void The_container_resolves_the_analysis_service_with_the_real_organization_service()
    {
        var provider = Build();
        using var scope = provider.CreateScope();

        Assert.IsType<PostAnalysisService>(scope.ServiceProvider.GetRequiredService<IPostAnalysisService>());
        Assert.IsType<OrganizationService>(scope.ServiceProvider.GetRequiredService<IOrganizationService>());
        Assert.IsType<DevelopmentAI>(scope.ServiceProvider.GetRequiredService<Reunio.Api.Integrations.AI.IAIClient>());
        Assert.IsType<Reunio.Api.Integrations.Storage.LocalFileBlobStorage>(
            scope.ServiceProvider.GetRequiredService<Reunio.Api.Integrations.Storage.IBlobStorageService>());
    }

    // ---------- Nearby organizations ----------

    [Fact]
    public async Task A_found_report_gets_the_nearby_organizations_nearest_first()
    {
        var provider = Build();
        var user = await NewUserAsync();

        var response = await AnalyzeAsync(provider, user.Id, FoundDogAt(BucharestLat, BucharestLon), 1);

        Assert.Equal(BucharestOrganizationsNearestFirst, response.NearbyOrganizations.Select(organization => organization.Id));
        var distances = response.NearbyOrganizations.Select(organization => organization.DistanceKm!.Value).ToList();
        Assert.Equal(distances.Order(), distances);
        Assert.DoesNotContain(response.NearbyOrganizations, organization => organization.Id == OrganizationSeedData.InactiveClinicId);
        Assert.DoesNotContain(response.NearbyOrganizations, organization => organization.Id == OrganizationSeedData.IdOf(15)); // 57 km
        Assert.False(string.IsNullOrEmpty(response.Ticket));
        Assert.True(response.IsAiAvailable);
    }

    [Fact]
    public async Task The_organization_settings_are_respected()
    {
        var user = await NewUserAsync();

        var limited = await AnalyzeAsync(
            Build(FakeAIMode.Deterministic, ("Matching:MaxNearbyOrganizations", "2")),
            user.Id, FoundDogAt(BucharestLat, BucharestLon), 1);
        Assert.Equal(BucharestOrganizationsNearestFirst.Take(2), limited.NearbyOrganizations.Select(organization => organization.Id));

        var narrow = await AnalyzeAsync(
            Build(FakeAIMode.Deterministic, ("Matching:NearbyOrganizationsRadiusKm", "5")),
            user.Id, FoundDogAt(BucharestLat, BucharestLon), 1);
        Assert.Equal(BucharestOrganizationsNearestFirst.Take(2), narrow.NearbyOrganizations.Select(organization => organization.Id));

        var wide = await AnalyzeAsync(
            Build(FakeAIMode.Deterministic, ("Matching:NearbyOrganizationsRadiusKm", "60"), ("Matching:MaxNearbyOrganizations", "10")),
            user.Id, FoundDogAt(BucharestLat, BucharestLon), 1);
        Assert.Equal(
            [.. BucharestOrganizationsNearestFirst, OrganizationSeedData.IdOf(15)],
            wide.NearbyOrganizations.Select(organization => organization.Id));
    }

    [Fact]
    public async Task A_found_report_with_no_organization_nearby_still_gets_its_analysis_and_ticket()
    {
        var provider = Build();
        var user = await NewUserAsync();

        var response = await AnalyzeAsync(provider, user.Id, FoundDogAt(DeltaLat, DeltaLon), 1);

        Assert.Empty(response.NearbyOrganizations);
        Assert.False(string.IsNullOrEmpty(response.Ticket));
        Assert.NotNull(response.Analysis); // the (fake) condition report is there
        Assert.Empty(TicketCandidates(provider, response.Ticket, user.Id));
    }

    [Fact]
    public async Task A_lost_report_gets_no_organizations()
    {
        var provider = Build();
        var user = await NewUserAsync();
        var finder = await NewUserAsync();
        var found = await AddPostAsync(finder, PostType.Found, AnimalSpecies.Dog, "Labrador");

        var response = await AnalyzeAsync(provider, user.Id, LostDogAt(BucharestLat, BucharestLon), 1);

        Assert.Empty(response.NearbyOrganizations);
        Assert.Null(response.Analysis); // condition reports are for found animals only
        Assert.Equal(found.Id, Assert.Single(response.Matches).Post.Id);
    }

    [Fact]
    public async Task An_ai_outage_does_not_take_the_organizations_with_it()
    {
        var provider = Build(FakeAIMode.Unavailable);
        var user = await NewUserAsync();
        await AddPostAsync(await NewUserAsync(), PostType.Lost, AnimalSpecies.Dog);

        var response = await AnalyzeAsync(provider, user.Id, FoundDogAt(BucharestLat, BucharestLon), 1);

        Assert.False(response.IsAiAvailable);
        Assert.Empty(response.Matches);
        Assert.Equal(BucharestOrganizationsNearestFirst, response.NearbyOrganizations.Select(organization => organization.Id));
        Assert.False(string.IsNullOrEmpty(response.Ticket));
    }

    // ---------- Invalid or missing location ----------

    [Theory]
    [InlineData(90.5, 26.0)]
    [InlineData(-91, 26.0)]
    [InlineData(44.4, 180.5)]
    [InlineData(44.4, -181)]
    [InlineData(double.NaN, 26.0)]
    [InlineData(44.4, double.PositiveInfinity)]
    public async Task An_invalid_location_is_a_bad_request_and_nothing_is_stored(double latitude, double longitude)
    {
        var provider = Build();
        var user = await NewUserAsync();

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => AnalyzeAsync(provider, user.Id, FoundDogAt(latitude, longitude), 1));

        Assert.Contains("must be between", exception.Message);
        Assert.Empty(StagedFiles()); // validation comes before the photos are staged
    }

    // ---------- AI candidates and sanitizing ----------

    [Fact]
    public async Task Only_real_candidates_are_sent_to_the_ai_and_the_deterministic_fake_scores_them()
    {
        var provider = Build();
        var analyst = await NewUserAsync();
        var other = await NewUserAsync();

        var labrador = await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador");
        var poodle = await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Poodle");
        // None of these may ever become a candidate:
        await AddPostAsync(other, PostType.Lost, AnimalSpecies.Cat, "Labrador");                         // other species
        await AddPostAsync(other, PostType.Found, AnimalSpecies.Dog, "Labrador");                        // same type
        await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador", status: PostStatus.Resolved);
        await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador", latitude: 46.7712, longitude: 23.6236); // Cluj, 324 km
        await AddPostAsync(analyst, PostType.Lost, AnimalSpecies.Dog, "Labrador");                       // the analyst's own

        var response = await AnalyzeAsync(provider, analyst.Id, FoundDogAt(BucharestLat, BucharestLon, "Labrador"), 1, 2);

        Assert.Equal([labrador.Id, poodle.Id], response.Matches.Select(match => match.Post.Id)); // 0.90 then 0.70
        Assert.Equal([MatchConfidence.Likely, MatchConfidence.Possible], response.Matches.Select(match => match.Confidence));
        Assert.All(response.Matches, match => Assert.NotEmpty(match.Reasons));
        Assert.Equal([labrador.Id, poodle.Id], TicketCandidates(provider, response.Ticket, analyst.Id));
        Assert.Equal(2, StagedFiles().Length); // both photos staged under drafts/
    }

    [Fact]
    public async Task An_empty_ai_result_gives_no_matches_but_keeps_the_organizations()
    {
        var provider = Build(FakeAIMode.Empty);
        var user = await NewUserAsync();
        await AddPostAsync(await NewUserAsync(), PostType.Lost, AnimalSpecies.Dog, "Labrador");

        var response = await AnalyzeAsync(provider, user.Id, FoundDogAt(BucharestLat, BucharestLon), 1);

        Assert.True(response.IsAiAvailable);
        Assert.Empty(response.Matches);
        Assert.Empty(TicketCandidates(provider, response.Ticket, user.Id));
        Assert.Equal(4, response.NearbyOrganizations.Count);
    }

    [Fact]
    public async Task Untrusted_ai_output_is_sanitized_and_the_ticket_holds_only_backend_generated_ids()
    {
        var provider = Build(FakeAIMode.Untrusted);
        var user = await NewUserAsync();
        var other = await NewUserAsync();
        var candidates = new List<Post>();
        for (var index = 0; index < 3; index++)
        {
            candidates.Add(await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador"));
        }

        var response = await AnalyzeAsync(provider, user.Id, FoundDogAt(BucharestLat, BucharestLon), 1);

        var sent = candidates.Select(post => post.Id).ToHashSet();
        var match = Assert.Single(response.Matches);
        Assert.Contains(match.Post.Id, sent);
        Assert.NotEqual(DevelopmentAI.UnknownCandidateId, match.Post.Id);
        Assert.True(match.Reasons.Count <= 3);
        Assert.All(match.Reasons, reason => Assert.InRange(reason.Length, 1, 200));

        Assert.NotNull(response.Analysis);
        Assert.True(response.Analysis.Observations.Count <= 8);
        Assert.All(response.Analysis.Observations, text => Assert.InRange(text.Length, 1, 300));
        Assert.True(response.Analysis.CareRecommendation!.Length <= 1000);
        Assert.Null(response.Analysis.Urgency);

        var ticketed = TicketCandidates(provider, response.Ticket, user.Id);
        Assert.All(ticketed, id => Assert.Contains(id, sent));
        Assert.DoesNotContain(DevelopmentAI.UnknownCandidateId, ticketed);
        Assert.Equal(ticketed.Count, ticketed.Distinct().Count());

        Assert.Equal(4, response.NearbyOrganizations.Count); // the organizations do not depend on the AI
    }

    [Fact]
    public async Task A_ticket_cannot_be_used_by_another_user()
    {
        var provider = Build();
        var user = await NewUserAsync();
        var stranger = await NewUserAsync();

        var response = await AnalyzeAsync(provider, user.Id, FoundDogAt(BucharestLat, BucharestLon), 1);

        var tickets = provider.GetRequiredService<IAnalysisTicketService>();
        Assert.True(tickets.TryRead(response.Ticket, user.Id, out _));
        Assert.False(tickets.TryRead(response.Ticket, stranger.Id, out _));
    }

    // ---------- Publishing is unchanged ----------

    [Fact]
    public async Task Analyze_then_publish_still_works_with_the_real_organization_service()
    {
        var provider = Build();
        var owner = await NewUserAsync();
        var publisher = await NewUserAsync();
        var existing = await AddPostAsync(owner, PostType.Lost, AnimalSpecies.Dog, "Labrador");
        var request = FoundDogAt(BucharestLat, BucharestLon, "Labrador");

        var analysis = await AnalyzeAsync(provider, publisher.Id, request, 1, 2);
        Assert.Equal(existing.Id, Assert.Single(analysis.Matches).Post.Id);
        Assert.Equal(4, analysis.NearbyOrganizations.Count);

        using var scope = provider.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IPostPublishingService>().PublishAsync(
            publisher.Id,
            new PublishPostRequestDto
            {
                PublishId = Guid.NewGuid(),
                Type = request.Type,
                Species = request.Species,
                Breed = request.Breed,
                IdentifyingDetails = request.IdentifyingDetails,
                Description = request.Description,
                Latitude = request.Latitude,
                Longitude = request.Longitude,
                LocationDescription = request.LocationDescription,
                IncidentAt = request.IncidentAt,
                IsLocationApproximate = request.IsLocationApproximate,
                Ticket = analysis.Ticket,
            },
            [TestFiles.File(TestFiles.Jpeg(1)), TestFiles.File(TestFiles.Jpeg(2))],
            CancellationToken.None);

        Assert.True(result.AnalysisApplied);
        await using var db = database.NewContext();
        var notification = await db.Notifications.AsNoTracking().SingleAsync(n => n.PostId == result.PostId);
        Assert.Equal(owner.Id, notification.RecipientId);
        Assert.Equal(existing.Id, notification.RelatedPostId);
        Assert.All(StagedFiles(), file => Assert.Contains($"{Path.DirectorySeparatorChar}posts{Path.DirectorySeparatorChar}", file));
    }

    // ---------- Candidate selection: radius before the limit ----------

    [Fact]
    public async Task Newer_posts_outside_the_radius_do_not_displace_eligible_posts()
    {
        var recorder = new RecordingAi();
        var sql = new SqlCapture();
        var provider = Build(FakeAIMode.Deterministic, recorder, sql,
            ("Matching:CandidateRadiusKm", "10"),
            ("Matching:MaxCandidates", "2"));
        var analyst = await NewUserAsync();
        var other = await NewUserAsync();
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var inside = await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador", createdAt: now.AddHours(-5));
        var northEast = Corner(10, east: true);
        var northWest = Corner(10, east: false);
        var newerEast = await AddPostAsync(
            other, PostType.Lost, AnimalSpecies.Dog, "Labrador", northEast.Latitude, northEast.Longitude, createdAt: now.AddHours(-1));
        var newestWest = await AddPostAsync(
            other, PostType.Lost, AnimalSpecies.Dog, "Labrador", northWest.Latitude, northWest.Longitude, createdAt: now);

        await AnalyzeAsync(provider, analyst.Id, FoundDogAt(BucharestLat, BucharestLon), 1);

        Assert.Equal([inside.Id], recorder.CandidateIds);
        Assert.DoesNotContain(newerEast.Id, recorder.CandidateIds);
        Assert.DoesNotContain(newestWest.Id, recorder.CandidateIds);
        Assert.Contains(sql.Commands, command =>
            command.Contains("ASIN(", StringComparison.OrdinalIgnoreCase)
            && (command.Contains("TOP(", StringComparison.OrdinalIgnoreCase)
                || command.Contains("FETCH NEXT", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task The_candidate_limit_keeps_the_newest_posts_inside_the_radius()
    {
        var recorder = new RecordingAi();
        var provider = Build(FakeAIMode.Deterministic, recorder, interceptor: null,
            ("Matching:CandidateRadiusKm", "10"),
            ("Matching:MaxCandidates", "2"));
        var analyst = await NewUserAsync();
        var other = await NewUserAsync();
        var now = new DateTimeOffset(2026, 6, 2, 12, 0, 0, TimeSpan.Zero);
        var oldest = await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador", createdAt: now.AddHours(-3));
        var middle = await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador", createdAt: now.AddHours(-2));
        var newestInside = await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador", createdAt: now.AddHours(-1));
        var outside = Corner(10, east: true);
        var newestOutside = await AddPostAsync(
            other, PostType.Lost, AnimalSpecies.Dog, "Labrador", outside.Latitude, outside.Longitude, createdAt: now);

        await AnalyzeAsync(provider, analyst.Id, FoundDogAt(BucharestLat, BucharestLon), 1);

        Assert.Equal([newestInside.Id, middle.Id], recorder.CandidateIds);
        Assert.DoesNotContain(oldest.Id, recorder.CandidateIds);
        Assert.DoesNotContain(newestOutside.Id, recorder.CandidateIds);
    }

    [Fact]
    public async Task Candidates_are_ordered_newest_first_with_a_stable_id_tie_break()
    {
        var recorder = new RecordingAi();
        var provider = Build(FakeAIMode.Deterministic, recorder, interceptor: null,
            ("Matching:CandidateRadiusKm", "10"),
            ("Matching:MaxCandidates", "5"));
        var analyst = await NewUserAsync();
        var other = await NewUserAsync();
        var tiedAt = new DateTimeOffset(2026, 6, 3, 12, 0, 0, TimeSpan.Zero);
        await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador", createdAt: tiedAt);
        await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador", createdAt: tiedAt);
        var newest = await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador", createdAt: tiedAt.AddHours(2));

        await AnalyzeAsync(provider, analyst.Id, FoundDogAt(BucharestLat, BucharestLon), 1);
        var first = recorder.CandidateIds.ToList();
        await AnalyzeAsync(provider, analyst.Id, FoundDogAt(BucharestLat, BucharestLon), 1);

        Assert.Equal(first, recorder.CandidateIds);
        await using var db = database.NewContext();
        var expected = await db.Posts.AsNoTracking()
            .Where(post => post.AuthorId == other.Id)
            .OrderByDescending(post => post.CreatedAt)
            .ThenByDescending(post => post.Id)
            .Select(post => post.Id)
            .ToListAsync();
        Assert.Equal(expected, first);
        Assert.Equal(newest.Id, first[0]);
    }

    [Fact]
    public async Task Candidate_selection_still_applies_the_existing_filters()
    {
        var recorder = new RecordingAi();
        var provider = Build(FakeAIMode.Deterministic, recorder, interceptor: null,
            ("Matching:CandidateRadiusKm", "10"),
            ("Matching:MaxCandidates", "30"));
        var analyst = await NewUserAsync();
        var other = await NewUserAsync();
        var now = new DateTimeOffset(2026, 6, 4, 12, 0, 0, TimeSpan.Zero);
        var match = await AddPostAsync(other, PostType.Found, AnimalSpecies.Dog, "Labrador", createdAt: now);
        var unknown = await AddPostAsync(other, PostType.Found, AnimalSpecies.Unknown, createdAt: now.AddMinutes(-1));
        await AddPostAsync(other, PostType.Found, AnimalSpecies.Cat, "Labrador", createdAt: now);
        await AddPostAsync(other, PostType.Lost, AnimalSpecies.Dog, "Labrador", createdAt: now);
        await AddPostAsync(other, PostType.Found, AnimalSpecies.Dog, "Labrador", status: PostStatus.Resolved, createdAt: now);
        await AddPostAsync(analyst, PostType.Found, AnimalSpecies.Dog, "Labrador", createdAt: now);
        await AddPostAsync(other, PostType.Found, AnimalSpecies.Dog, "Labrador", latitude: 46.7712, longitude: 23.6236, createdAt: now);
        var outside = Corner(10, east: false);
        await AddPostAsync(
            other, PostType.Found, AnimalSpecies.Dog, "Labrador", outside.Latitude, outside.Longitude, createdAt: now.AddHours(1));

        await AnalyzeAsync(provider, analyst.Id, LostDogAt(BucharestLat, BucharestLon), 1);

        Assert.Equal([match.Id, unknown.Id], recorder.CandidateIds);
    }

    /// <summary>A point in a corner of the bounding box, outside the circle the box was built for.</summary>
    private static (double Latitude, double Longitude) Corner(double radiusKm, bool east)
    {
        var box = GeoMath.BoundingBox(BucharestLat, BucharestLon, radiusKm);
        var edgeLon = east ? box.MaxLon : box.MinLon;
        var latitude = box.MaxLat + (BucharestLat - box.MaxLat) * 0.05;
        var longitude = edgeLon + (BucharestLon - edgeLon) * 0.05;
        Assert.InRange(latitude, box.MinLat, box.MaxLat);
        Assert.InRange(longitude, box.MinLon, box.MaxLon);
        Assert.True(GeoMath.HaversineKm(BucharestLat, BucharestLon, latitude, longitude) > radiusKm);
        return (latitude, longitude);
    }

    /// <summary>Records the candidate ids in the order the analysis service sent them.</summary>
    private sealed class RecordingAi : IAIClient
    {
        public IReadOnlyList<Guid> CandidateIds { get; private set; } = [];

        public Task<AIAnalysisResult> AnalyzeAsync(AIAnalysisRequest request, CancellationToken cancellationToken)
        {
            CandidateIds = request.Candidates.Select(candidate => candidate.PostId).ToList();
            return Task.FromResult(new AIAnalysisResult());
        }
    }

    private sealed class SqlCapture : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
