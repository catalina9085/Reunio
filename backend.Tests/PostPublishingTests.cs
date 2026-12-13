using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Integrations.AI;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services;
using Reunio.Api.Services.Analysis;
using Reunio.Api.Services.Mapping;

namespace Reunio.Api.Tests;

/// <summary>
/// End-to-end tests of analyze -> publish with the REAL PostAnalysisService, AnalysisTicketService and
/// PostPublishingService on a REAL (temporary LocalDB) database. Only Azure (AI, Blob Storage) is faked.
/// </summary>
public sealed class PostPublishingTests : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private const double Lat = 44.4268;
    private const double Lon = 26.1025;

    private readonly DatabaseFixture _database;
    private readonly TestTime _time = new();
    private readonly FakeBlobStorage _blobs = new();
    private readonly FakeAIClient _ai = new();
    private readonly IOptions<MatchingOptions> _matching = Options.Create(new MatchingOptions());
    private readonly IOptions<StorageOptions> _storage = Options.Create(new StorageOptions());
    private readonly AnalysisTicketService _tickets;
    private readonly ReunioDbContext _db;
    private readonly List<ReunioDbContext> _contexts = [];
    private readonly DateTimeOffset _incidentAt;

    public PostPublishingTests(DatabaseFixture database)
    {
        _database = database;
        _db = database.NewContext();
        _tickets = new AnalysisTicketService(
            new EphemeralDataProtectionProvider(), _storage, _time, NullLogger<AnalysisTicketService>.Instance);
        _incidentAt = _time.Now.AddHours(-3);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        foreach (var context in _contexts)
        {
            await context.DisposeAsync();
        }
    }

    // =====================================================================================
    // Scenario 1: no analysis
    // =====================================================================================

    [Fact]
    public async Task Publish_without_a_ticket_publishes_normally_and_notifies_nobody()
    {
        var (owner, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.Equal(report.PublishId, result.PostId);
        Assert.False(result.AnalysisApplied);
        Assert.Empty(await ClaimsOf(publisher));
        await AssertPostMatchesAsync(report);
        Assert.Empty(await NotificationsFor(result.PostId));
        Assert.Contains($"posts/{result.PostId:N}/0.jpg", _blobs.Blobs.Keys);
        Assert.Equal(0, _ai.Calls); // publishing never calls the AI
        Assert.Empty(await _db.Notifications.AsNoTracking().Where(n => n.RecipientId == owner.Id).ToListAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Publish_with_a_blank_ticket_is_the_same_as_no_ticket(string? ticket)
    {
        var (_, publisher, _) = await SetUpAsync();
        var report = FoundReport();
        report.Ticket = ticket;

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.False(result.AnalysisApplied);
        Assert.Empty(await NotificationsFor(result.PostId));
    }

    // =====================================================================================
    // Scenario 2: valid analysis, nothing changed
    // =====================================================================================

    [Fact]
    public async Task Publish_with_a_matching_ticket_notifies_the_owner_of_the_candidate()
    {
        var (owner, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.9));
        var report = FoundReport();

        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1), TestFiles.Jpeg(2)));
        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1), TestFiles.Jpeg(2)));

        Assert.True(result.AnalysisApplied);
        Assert.Equal(report.PublishId, result.PostId);
        var notification = Assert.Single(await NotificationsFor(result.PostId));
        Assert.Equal(owner.Id, notification.RecipientId);
        Assert.Equal(NotificationType.PossibleMatch, notification.Type);
        Assert.Equal(candidate.Id, notification.RelatedPostId);

        // The staged analysis photos are cleaned up; the final ones exist for every photo.
        Assert.DoesNotContain(_blobs.Blobs.Keys, name => name.StartsWith("drafts/"));
        Assert.Contains($"posts/{result.PostId:N}/0.jpg", _blobs.Blobs.Keys);
        Assert.Contains($"posts/{result.PostId:N}/1.jpg", _blobs.Blobs.Keys);
    }

    [Fact]
    public async Task Harmless_differences_are_normalized_before_comparing()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.9));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        // Extra spaces, blank-vs-null text and the same instant written with another UTC offset are not real changes.
        report.Description = "  " + report.Description + "   ";
        report.Breed = "  " + report.Breed + " ";
        report.IncidentAt = report.IncidentAt!.Value.ToOffset(TimeSpan.FromHours(3));

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.Single(await NotificationsFor(result.PostId));
    }

    [Fact]
    public async Task A_match_below_the_notification_threshold_is_shown_but_does_not_notify()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.50)); // above MinSuggestionScore (0.45), below MinNotificationScore (0.65)
        var report = FoundReport();

        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));
        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.Empty(await NotificationsFor(result.PostId));
    }

    [Fact]
    public async Task Two_strong_candidates_notify_two_owners()
    {
        var (ownerA, publisher, candidateA) = await SetUpAsync();
        var ownerB = await NewUserAsync();
        var candidateB = await SeedPostAsync(ownerB, PostType.Lost);
        AIReturns((candidateA, 0.9), (candidateB, 0.7));
        var report = FoundReport();

        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)), expectedMatches: 2);
        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        var recipients = (await NotificationsFor(result.PostId)).Select(n => n.RecipientId).ToHashSet();
        Assert.Equal(new HashSet<Guid> { ownerA.Id, ownerB.Id }, recipients);
    }

    [Fact]
    public async Task The_analysis_stores_a_fingerprint_of_every_photo_in_the_ticket()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.9));
        var report = FoundReport();
        var ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1), TestFiles.Png(2)));

        Assert.True(_tickets.TryRead(ticket, publisher.Id, out var session));
        Assert.Equal(2, session!.Photos.Count);
        Assert.All(session.Photos, photo => Assert.Equal(64, photo.Sha256.Length));
        Assert.Equal(["image/jpeg", "image/png"], session.Photos.OrderBy(p => p.SortOrder).Select(p => p.ContentType));
    }

    // =====================================================================================
    // Scenario 3: the data changed after the analysis. Still publishes, never notifies.
    // =====================================================================================

    [Theory]
    [InlineData("Type")]
    [InlineData("Species")]
    [InlineData("Breed")]
    [InlineData("IdentifyingDetails")]
    [InlineData("Description")]
    [InlineData("Latitude")]
    [InlineData("Longitude")]
    [InlineData("LocationDescription")]
    [InlineData("IncidentAt")]
    [InlineData("IsLocationApproximate")]
    public async Task Changing_a_form_field_after_analysis_publishes_the_new_version_without_notifications(string field)
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        switch (field)
        {
            case "Type": report.Type = PostType.Lost; break;
            case "Species": report.Species = AnimalSpecies.Cat; break;
            case "Breed": report.Breed = "Poodle"; break;
            case "IdentifyingDetails": report.IdentifyingDetails = "Blue collar"; break;
            case "Description": report.Description = "A different description"; break;
            case "Latitude": report.Latitude += 0.001; break;
            case "Longitude": report.Longitude += 0.001; break;
            case "LocationDescription": report.LocationDescription = "Another place"; break;
            case "IncidentAt": report.IncidentAt = report.IncidentAt!.Value.AddMinutes(-1); break;
            case "IsLocationApproximate": report.IsLocationApproximate = true; break;
            default: throw new ArgumentOutOfRangeException(nameof(field));
        }

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        await AssertPostMatchesAsync(report); // the CURRENT version was published
        Assert.False(result.AnalysisApplied);
        Assert.Empty(await ClaimsOf(publisher)); // a stale ticket is not even claimed
        Assert.Empty(await NotificationsFor(result.PostId));
        Assert.DoesNotContain(_blobs.Blobs.Keys, name => name.StartsWith("drafts/")); // staged photos still cleaned up
    }

    [Fact]
    public async Task Removing_a_detail_that_was_analyzed_invalidates_the_analysis()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        report.Breed = null;

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.Empty(await NotificationsFor(result.PostId));
    }

    [Fact]
    public async Task Changing_the_animal_name_of_a_lost_report_invalidates_the_analysis()
    {
        var owner = await NewUserAsync();
        var publisher = await NewUserAsync();
        var candidate = await SeedPostAsync(owner, PostType.Found);
        AIReturns((candidate, 0.95));
        var report = LostReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        report.AnimalName = "Max"; // analyzed as "Rex"

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        await AssertPostMatchesAsync(report);
        Assert.Empty(await NotificationsFor(result.PostId));
    }

    [Fact]
    public async Task A_lost_report_that_did_not_change_is_matched_and_notifies()
    {
        var owner = await NewUserAsync();
        var publisher = await NewUserAsync();
        var candidate = await SeedPostAsync(owner, PostType.Found);
        AIReturns((candidate, 0.95));
        var report = LostReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.Equal(owner.Id, Assert.Single(await NotificationsFor(result.PostId)).RecipientId);
    }

    [Theory]
    [InlineData("ReplaceOnePhoto")]
    [InlineData("ReorderPhotos")]
    [InlineData("RemoveOnePhoto")]
    [InlineData("AddAPhoto")]
    [InlineData("ChangeOneByteKeepingTheSize")]
    public async Task Changing_the_photos_after_analysis_publishes_the_new_photos_without_notifications(string change)
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        var a = TestFiles.Jpeg(1);
        var b = TestFiles.Jpeg(2);
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(a, b));

        var newPhotos = change switch
        {
            "ReplaceOnePhoto" => Photos(a, TestFiles.Jpeg(3)),
            "ReorderPhotos" => Photos(b, a),
            "RemoveOnePhoto" => Photos(a),
            "AddAPhoto" => Photos(a, b, TestFiles.Jpeg(3)),
            "ChangeOneByteKeepingTheSize" => Photos(a, FlipOneByte(b)),
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

        var result = await Publish(publisher, report, newPhotos);

        Assert.False(result.AnalysisApplied);
        Assert.Empty(await NotificationsFor(result.PostId));

        // The published photos are the CURRENT ones, in the current order.
        var images = await _db.PostImages.AsNoTracking().Where(i => i.PostId == result.PostId).OrderBy(i => i.SortOrder).ToListAsync();
        Assert.Equal(newPhotos.Count, images.Count);
        Assert.Equal(Enumerable.Range(0, newPhotos.Count), images.Select(i => i.SortOrder));
    }

    [Fact]
    public async Task The_same_photo_bytes_uploaded_again_still_match()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1), TestFiles.Png(2)));

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1), TestFiles.Png(2)));

        Assert.Single(await NotificationsFor(result.PostId));
    }

    // =====================================================================================
    // Bad tickets are ignored (never an error), never trusted
    // =====================================================================================

    [Fact]
    public async Task An_expired_ticket_is_ignored_and_the_post_is_still_published()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        _time.Advance(TimeSpan.FromMinutes(_matching.Value.AnalysisLifetimeMinutes + 1));

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        await AssertPostMatchesAsync(report);
        Assert.False(result.AnalysisApplied);
        Assert.Empty(await NotificationsFor(result.PostId));
    }

    [Fact]
    public async Task A_ticket_one_minute_before_expiry_is_still_honoured()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        _time.Advance(TimeSpan.FromMinutes(_matching.Value.AnalysisLifetimeMinutes - 1));

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.True(result.AnalysisApplied);
        Assert.Single(await NotificationsFor(result.PostId));
    }

    [Fact]
    public async Task A_tampered_ticket_is_ignored()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        var ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));
        var middle = ticket.Length / 2;
        report.Ticket = ticket[..middle] + (ticket[middle] == 'A' ? 'B' : 'A') + ticket[(middle + 1)..];

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.False(result.AnalysisApplied);
        Assert.Empty(await NotificationsFor(result.PostId));
    }

    [Fact]
    public async Task A_garbage_ticket_is_ignored()
    {
        var (_, publisher, _) = await SetUpAsync();
        var report = FoundReport();
        report.Ticket = "this-is-not-a-ticket";

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        await AssertPostMatchesAsync(report);
        Assert.False(result.AnalysisApplied);
        Assert.Empty(await NotificationsFor(result.PostId));
    }

    [Fact]
    public async Task Another_users_ticket_is_ignored_even_when_the_content_is_identical()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        var thief = await NewUserAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();

        // `publisher` analyzed it; `thief` sends the very same form, photos and ticket.
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));
        var result = await Publish(thief, report, Photos(TestFiles.Jpeg(1)));

        var post = await _db.Posts.AsNoTracking().SingleAsync(p => p.Id == result.PostId);
        Assert.Equal(thief.Id, post.AuthorId);
        Assert.False(result.AnalysisApplied);
        Assert.Empty(await ClaimsOf(thief));
        Assert.Empty(await NotificationsFor(result.PostId));
    }

    // =====================================================================================
    // Candidates are re-checked in the database at publish time
    // =====================================================================================

    [Fact]
    public async Task A_candidate_that_was_resolved_after_the_analysis_is_not_notified()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        await using (var other = _database.NewContext())
        {
            var tracked = await other.Posts.SingleAsync(p => p.Id == candidate.Id);
            tracked.Status = PostStatus.Resolved;
            tracked.ResolvedAt = _time.Now;
            await other.SaveChangesAsync();
        }

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.Empty(await NotificationsFor(result.PostId));
    }

    [Fact]
    public async Task An_owner_who_turned_notifications_off_after_the_analysis_is_not_notified()
    {
        var (owner, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        await using (var other = _database.NewContext())
        {
            var tracked = await other.Users.SingleAsync(u => u.Id == owner.Id);
            tracked.NotifyPossibleMatches = false;
            await other.SaveChangesAsync();
        }

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.Empty(await NotificationsFor(result.PostId));
    }

    // =====================================================================================
    // Idempotency
    // =====================================================================================

    [Fact]
    public async Task Repeating_a_publish_returns_the_same_post_and_creates_no_duplicates()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        var first = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));
        var second = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.Equal(first.PostId, second.PostId);
        Assert.Equal(first.CreatedAt, second.CreatedAt);
        Assert.True(first.AnalysisApplied);
        Assert.True(second.AnalysisApplied); // the retry reports the ORIGINAL value
        Assert.Equal(1, await _db.Posts.CountAsync(p => p.Id == first.PostId));
        Assert.Equal(1, await _db.PostImages.CountAsync(i => i.PostId == first.PostId));
        Assert.Single(await NotificationsFor(first.PostId));
    }

    [Fact]
    public async Task A_retry_succeeds_even_when_the_ticket_has_expired_in_the_meantime()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));
        var first = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        _time.Advance(TimeSpan.FromHours(5));
        var retry = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.Equal(first.PostId, retry.PostId);
        Assert.True(first.AnalysisApplied);
        Assert.True(retry.AnalysisApplied); // even though the ticket can no longer be read
        Assert.Single(await NotificationsFor(first.PostId));
    }

    [Fact]
    public async Task A_retry_does_not_need_to_resend_the_photos()
    {
        var (_, publisher, _) = await SetUpAsync();
        var report = FoundReport();
        var first = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        var retry = await Publish(publisher, report, Photos());

        Assert.Equal(first.PostId, retry.PostId);
    }

    [Fact]
    public async Task Concurrent_requests_with_the_same_publish_id_create_one_post_and_one_notification()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        // Two separate DbContexts, like two simultaneous HTTP requests.
        var results = await Task.WhenAll(
            Task.Run(() => Publish(publisher, report, Photos(TestFiles.Jpeg(1)))),
            Task.Run(() => Publish(publisher, report, Photos(TestFiles.Jpeg(1)))));

        Assert.Equal(results[0].PostId, results[1].PostId);
        Assert.All(results, result => Assert.True(result.AnalysisApplied)); // both report the one real outcome
        Assert.Equal(1, await _db.Posts.CountAsync(p => p.Id == report.PublishId));
        Assert.Single(await ClaimsOf(publisher));
        Assert.Single(await NotificationsFor(report.PublishId!.Value));
    }

    [Fact]
    public async Task A_publish_id_that_belongs_to_another_user_is_a_conflict()
    {
        var (_, publisher, _) = await SetUpAsync();
        var intruder = await NewUserAsync();
        var report = FoundReport();
        await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        await Assert.ThrowsAsync<ConflictException>(() => Publish(intruder, report, Photos(TestFiles.Jpeg(1))));
    }

    [Fact]
    public async Task A_storage_failure_publishes_nothing_and_the_same_request_can_be_retried()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        _blobs.FailUploads = true;
        await Assert.ThrowsAsync<DependencyFailureException>(() => Publish(publisher, report, Photos(TestFiles.Jpeg(1))));
        Assert.False(await _db.Posts.AnyAsync(p => p.Id == report.PublishId));

        _blobs.FailUploads = false;
        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.True(result.AnalysisApplied);
        Assert.Single(await NotificationsFor(result.PostId)); // the ticket was still good
    }

    // =====================================================================================
    // The request itself must still be valid (a ticket never excuses an invalid post)
    // =====================================================================================

    [Fact]
    public async Task Publishing_without_photos_is_rejected_even_with_a_valid_ticket()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        await Assert.ThrowsAsync<BadRequestException>(() => Publish(publisher, report, Photos()));

        Assert.False(await _db.Posts.AnyAsync(p => p.Id == report.PublishId));
    }

    [Fact]
    public async Task A_date_in_the_future_is_rejected()
    {
        var (_, publisher, _) = await SetUpAsync();
        var report = FoundReport();
        report.IncidentAt = _time.Now.AddHours(1);

        await Assert.ThrowsAsync<BadRequestException>(() => Publish(publisher, report, Photos(TestFiles.Jpeg(1))));
    }

    [Fact]
    public async Task A_lost_report_with_unknown_species_is_rejected()
    {
        var (_, publisher, _) = await SetUpAsync();
        var report = LostReport();
        report.Species = AnimalSpecies.Unknown;

        await Assert.ThrowsAsync<BadRequestException>(() => Publish(publisher, report, Photos(TestFiles.Jpeg(1))));
    }

    [Fact]
    public async Task A_file_that_is_not_an_image_is_rejected()
    {
        var (_, publisher, _) = await SetUpAsync();
        var report = FoundReport();

        await Assert.ThrowsAsync<BadRequestException>(
            () => Publish(publisher, report, Photos("definitely not an image"u8.ToArray())));
    }

    [Theory]
    [InlineData(false)] // missing
    [InlineData(true)]  // empty guid
    public async Task A_missing_or_empty_publish_id_is_rejected(bool emptyGuid)
    {
        var (_, publisher, _) = await SetUpAsync();
        var report = FoundReport();
        report.PublishId = emptyGuid ? Guid.Empty : null;

        await Assert.ThrowsAsync<BadRequestException>(() => Publish(publisher, report, Photos(TestFiles.Jpeg(1))));
    }

    // =====================================================================================
    // Single-use tickets: one analysis can be applied to exactly one publication
    // =====================================================================================

    [Fact]
    public async Task The_first_publication_claims_the_ticket()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.9));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));
        Assert.True(_tickets.TryRead(report.Ticket, publisher.Id, out var session));

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.True(result.AnalysisApplied);
        var claim = Assert.Single(await ClaimsOf(publisher));
        Assert.Equal(session!.AnalysisId, claim.AnalysisId);
        Assert.Equal(report.PublishId, claim.PostId);
        Assert.Single(await NotificationsFor(result.PostId));
    }

    [Fact]
    public async Task The_same_ticket_with_a_different_publish_id_publishes_normally_without_notifications()
    {
        var (owner, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var first = FoundReport();
        first.Ticket = await AnalyzeAsync(publisher, first, Photos(TestFiles.Jpeg(1)));
        var firstResult = await Publish(publisher, first, Photos(TestFiles.Jpeg(1)));

        // Identical form, identical photos, identical (still valid) ticket, but a NEW publish id: a second post.
        var second = FoundReport();
        second.Ticket = first.Ticket;
        var secondResult = await Publish(publisher, second, Photos(TestFiles.Jpeg(1)));

        Assert.True(firstResult.AnalysisApplied);
        Assert.False(secondResult.AnalysisApplied);
        Assert.Equal(second.PublishId, secondResult.PostId);
        await AssertPostMatchesAsync(second); // still published, from its own request
        Assert.Contains($"posts/{secondResult.PostId:N}/0.jpg", _blobs.Blobs.Keys);
        Assert.Empty(await NotificationsFor(secondResult.PostId));

        // The owner was notified exactly once overall (by the first post), and the claim still belongs to it.
        var all = await _db.Notifications.AsNoTracking().Where(n => n.RecipientId == owner.Id).ToListAsync();
        Assert.Equal(firstResult.PostId, Assert.Single(all).PostId);
        Assert.Equal(first.PublishId, Assert.Single(await ClaimsOf(publisher)).PostId);
    }

    [Fact]
    public async Task A_ticket_claimed_by_another_api_instance_is_unusable_here()
    {
        // Single-use lives in SQL, not in memory: a claim written by anyone (another instance, before a restart...)
        // is honoured by a brand new service instance with its own DbContext.
        var (owner, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));
        Assert.True(_tickets.TryRead(report.Ticket, publisher.Id, out var session));

        var earlier = await SeedPostAsync(publisher, PostType.Found);
        await using (var other = _database.NewContext())
        {
            other.AnalysisTicketClaims.Add(new AnalysisTicketClaim
            {
                AnalysisId = session!.AnalysisId, PostId = earlier.Id, ClaimedAt = _time.Now, ExpiresAt = session.ExpiresAt,
            });
            await other.SaveChangesAsync();
        }

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.False(result.AnalysisApplied);
        Assert.True(await _db.Posts.AnyAsync(p => p.Id == report.PublishId));
        Assert.Empty(await _db.Notifications.AsNoTracking().Where(n => n.RecipientId == owner.Id).ToListAsync());
        Assert.Single(await ClaimsOf(publisher));
    }

    [Fact]
    public async Task Concurrent_publications_with_different_publish_ids_cannot_both_apply_the_same_ticket()
    {
        // Repeated so that a race that only shows up sometimes would be caught.
        for (var round = 0; round < 8; round++)
        {
            var (owner, publisher, candidate) = await SetUpAsync();
            AIReturns((candidate, 0.95));
            var a = FoundReport();
            a.Ticket = await AnalyzeAsync(publisher, a, Photos(TestFiles.Jpeg(1)));
            var b = FoundReport();
            b.Ticket = a.Ticket;

            // Two separate DbContexts, like two simultaneous HTTP requests (or two API instances).
            var results = await Task.WhenAll(
                Task.Run(() => Publish(publisher, a, Photos(TestFiles.Jpeg(1)))),
                Task.Run(() => Publish(publisher, b, Photos(TestFiles.Jpeg(1)))));

            // Both posts exist, exactly one applied the analysis, and the owner got exactly one notification.
            Assert.Equal(2, await _db.Posts.CountAsync(p => p.Id == a.PublishId || p.Id == b.PublishId));
            Assert.Equal(1, results.Count(result => result.AnalysisApplied));
            var notifications = await _db.Notifications.AsNoTracking().Where(n => n.RecipientId == owner.Id).ToListAsync();
            var notification = Assert.Single(notifications);
            var winner = results.Single(result => result.AnalysisApplied);
            Assert.Equal(winner.PostId, notification.PostId);

            Assert.Equal(winner.PostId, Assert.Single(await ClaimsOf(publisher)).PostId);
        }
    }

    [Fact]
    public async Task A_ticket_that_did_not_match_is_not_consumed()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var original = FoundReport();
        original.Ticket = await AnalyzeAsync(publisher, original, Photos(TestFiles.Jpeg(1)));

        // The user publishes an EDITED version first: the ticket is ignored and must stay unclaimed.
        var edited = FoundReport();
        edited.Ticket = original.Ticket;
        edited.Description = "Edited after the analysis";
        var editedResult = await Publish(publisher, edited, Photos(TestFiles.Jpeg(1)));
        Assert.False(editedResult.AnalysisApplied);
        Assert.Empty(await ClaimsOf(publisher));

        // The report that was really analyzed can still use it.
        var result = await Publish(publisher, original, Photos(TestFiles.Jpeg(1)));
        Assert.True(result.AnalysisApplied);
    }

    [Fact]
    public async Task A_failed_publication_does_not_consume_the_ticket()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        _blobs.FailUploads = true;
        await Assert.ThrowsAsync<DependencyFailureException>(() => Publish(publisher, report, Photos(TestFiles.Jpeg(1))));
        Assert.Empty(await ClaimsOf(publisher));

        // Another publication (new id) may use the ticket, because the first one never happened.
        _blobs.FailUploads = false;
        var other = FoundReport();
        other.Ticket = report.Ticket;
        var result = await Publish(publisher, other, Photos(TestFiles.Jpeg(1)));

        Assert.True(result.AnalysisApplied);
    }

    [Fact]
    public async Task A_ticket_without_eligible_candidates_is_still_claimed_and_applied()
    {
        // "Applied" means the analysis was validated and used (here it produced no notification), not "someone was notified".
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.50)); // below the notification threshold
        var report = FoundReport();
        report.Ticket = await AnalyzeAsync(publisher, report, Photos(TestFiles.Jpeg(1)));

        var result = await Publish(publisher, report, Photos(TestFiles.Jpeg(1)));

        Assert.True(result.AnalysisApplied);
        Assert.Empty(await NotificationsFor(result.PostId));
        Assert.Single(await ClaimsOf(publisher));
    }

    // =====================================================================================
    // analysisApplied in the response, and idempotent retries
    // =====================================================================================

    [Fact]
    public async Task A_retry_returns_the_original_analysis_applied_value_whatever_the_retry_carries()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));

        // Original WITH analysis: a retry that forgot the ticket (or changed the data) still says true.
        var withAnalysis = FoundReport();
        withAnalysis.Ticket = await AnalyzeAsync(publisher, withAnalysis, Photos(TestFiles.Jpeg(1)));
        var first = await Publish(publisher, withAnalysis, Photos(TestFiles.Jpeg(1)));
        var ticket = withAnalysis.Ticket;
        withAnalysis.Ticket = null;
        var retryWithoutTicket = await Publish(publisher, withAnalysis, Photos());

        // Original WITHOUT analysis: a retry that now carries a perfectly valid ticket still says false.
        var withoutAnalysis = FoundReport();
        var firstPlain = await Publish(publisher, withoutAnalysis, Photos(TestFiles.Jpeg(1)));
        withoutAnalysis.Ticket = await AnalyzeAsync(publisher, withoutAnalysis, Photos(TestFiles.Jpeg(1)));
        var retryWithTicket = await Publish(publisher, withoutAnalysis, Photos(TestFiles.Jpeg(1)));

        Assert.True(first.AnalysisApplied);
        Assert.True(retryWithoutTicket.AnalysisApplied);
        Assert.False(firstPlain.AnalysisApplied);
        Assert.False(retryWithTicket.AnalysisApplied);
        Assert.NotNull(ticket);

        // The retries created nothing new: still one claim, one notification overall.
        Assert.Single(await ClaimsOf(publisher));
        Assert.Empty(await NotificationsFor(withoutAnalysis.PublishId!.Value));
        Assert.Single(await NotificationsFor(withAnalysis.PublishId!.Value));
    }

    [Fact]
    public async Task A_retry_of_a_publication_that_lost_the_claim_still_reports_false()
    {
        var (_, publisher, candidate) = await SetUpAsync();
        AIReturns((candidate, 0.95));
        var first = FoundReport();
        first.Ticket = await AnalyzeAsync(publisher, first, Photos(TestFiles.Jpeg(1)));
        await Publish(publisher, first, Photos(TestFiles.Jpeg(1)));

        var second = FoundReport();
        second.Ticket = first.Ticket;
        var original = await Publish(publisher, second, Photos(TestFiles.Jpeg(1)));
        var retry = await Publish(publisher, second, Photos(TestFiles.Jpeg(1)));

        Assert.False(original.AnalysisApplied);
        Assert.False(retry.AnalysisApplied);
        Assert.Equal(original.PostId, retry.PostId);
        Assert.Empty(await NotificationsFor(second.PublishId!.Value));
    }

    // =====================================================================================
    // Helpers
    // =====================================================================================

    private PostPublishingService Publisher()
    {
        var context = _database.NewContext();
        _contexts.Add(context);
        return new PostPublishingService(
            context, _blobs, _tickets, _matching, _storage, _time, NullLogger<PostPublishingService>.Instance);
    }

    private PostAnalysisService Analyzer()
    {
        var context = _database.NewContext();
        _contexts.Add(context);
        return new PostAnalysisService(
            context, _ai, _blobs, new FakeOrganizationService(), _tickets, new PostMapper(_blobs, _storage),
            _matching, _storage, _time, NullLogger<PostAnalysisService>.Instance);
    }

    private Task<Reunio.Api.DTOs.Posts.PublishPostResponseDto> Publish(
        User user, PublishPostRequestDto report, IReadOnlyList<IFormFile> photos) =>
        Publisher().PublishAsync(user.Id, report, photos, CancellationToken.None);

    /// <summary>Runs the real analyze step for the report and returns the ticket. Asserts the AI matches really came back, so "no notification" assertions elsewhere are meaningful.</summary>
    private async Task<string> AnalyzeAsync(
        User user, PublishPostRequestDto report, IReadOnlyList<IFormFile> photos, int expectedMatches = 1)
    {
        var request = new AnalyzePostRequestDto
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

        var response = await Analyzer().AnalyzeAsync(user.Id, "en", request, photos, CancellationToken.None);

        Assert.Equal(expectedMatches, response.Matches.Count);
        return response.Ticket;
    }

    private void AIReturns(params (Post Candidate, double Score)[] matches) =>
        _ai.Result = new AIAnalysisResult
        {
            Matches = matches
                .Select(m => new AIMatchResult { PostId = m.Candidate.Id, Score = m.Score, Reasons = ["Same species"] })
                .ToList(),
        };

    private async Task<(User Owner, User Publisher, Post Candidate)> SetUpAsync()
    {
        var owner = await NewUserAsync();
        var publisher = await NewUserAsync();
        var candidate = await SeedPostAsync(owner, PostType.Lost);
        return (owner, publisher, candidate);
    }

    private async Task<User> NewUserAsync()
    {
        var user = new User { ExternalUserId = $"ext-{Guid.NewGuid():N}", DisplayName = "Test user" };
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        return user;
    }

    private async Task<Post> SeedPostAsync(User author, PostType type)
    {
        var post = new Post
        {
            AuthorId = author.Id,
            Type = type,
            Species = AnimalSpecies.Dog,
            AnimalName = type == PostType.Lost ? "Existing" : null,
            Latitude = Lat,
            Longitude = Lon,
            IncidentAt = _incidentAt.AddDays(-1),
            Status = PostStatus.Active,
            CreatedAt = _time.Now,
            UpdatedAt = _time.Now,
        };

        _db.Posts.Add(post);
        await _db.SaveChangesAsync();
        return post;
    }

    private PublishPostRequestDto FoundReport() => new()
    {
        PublishId = Guid.NewGuid(),
        Type = PostType.Found,
        Species = AnimalSpecies.Dog,
        Breed = "Labrador",
        IdentifyingDetails = "Red collar",
        Description = "Found near the park",
        Latitude = Lat,
        Longitude = Lon,
        LocationDescription = "Central Park",
        IncidentAt = _incidentAt,
        IsLocationApproximate = false,
    };

    private PublishPostRequestDto LostReport()
    {
        var report = FoundReport();
        report.Type = PostType.Lost;
        report.AnimalName = "Rex";
        return report;
    }

    private static List<IFormFile> Photos(params byte[][] files) => files.Select(TestFiles.File).ToList();

    /// <summary>
    /// A different valid photo. Corrupting one byte of a JPEG would make the sanitizer reject the upload,
    /// so the change is a real image whose sanitized fingerprint cannot match the analyzed one.
    /// </summary>
    private static byte[] FlipOneByte(byte[] bytes)
    {
        using var bitmap = SkiaSharp.SKBitmap.Decode(bytes);
        bitmap!.Erase(SkiaSharp.SKColors.Lime);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        return encoded!.ToArray();
    }

    /// <summary>Ticket claims made by this user's posts (the test database is shared by the whole class, so never count globally).</summary>
    private async Task<List<AnalysisTicketClaim>> ClaimsOf(User author) =>
        await _db.AnalysisTicketClaims.AsNoTracking().Where(claim => claim.Post.AuthorId == author.Id).ToListAsync();

    private async Task<List<Notification>> NotificationsFor(Guid postId) =>
        await _db.Notifications.AsNoTracking().Where(n => n.PostId == postId).ToListAsync();

    /// <summary>The stored post equals the request: what was published is the current version, not an old snapshot.</summary>
    private async Task AssertPostMatchesAsync(PublishPostRequestDto report)
    {
        var post = await _db.Posts.AsNoTracking().SingleAsync(p => p.Id == report.PublishId);

        Assert.Equal(report.Type, post.Type);
        Assert.Equal(report.Species, post.Species);
        Assert.Equal(report.Type == PostType.Lost ? report.AnimalName : null, post.AnimalName);
        Assert.Equal(report.Breed?.Trim(), post.Breed);
        Assert.Equal(report.IdentifyingDetails, post.IdentifyingDetails);
        Assert.Equal(report.Description, post.Description);
        Assert.Equal(report.Latitude, post.Latitude);
        Assert.Equal(report.Longitude, post.Longitude);
        Assert.Equal(report.LocationDescription, post.LocationDescription);
        Assert.Equal(report.IncidentAt!.Value.UtcDateTime, post.IncidentAt.UtcDateTime);
        Assert.Equal(report.IsLocationApproximate, post.IsLocationApproximate);
        Assert.Equal(PostStatus.Active, post.Status);
    }
}
