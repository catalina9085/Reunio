using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.Tests;

/// <summary>
/// TEST-HOST HTTP TESTS (see <see cref="TestApiHost"/>): real Kestrel, the real controllers, JSON options, model
/// validation, exception mapping, the authorization fallback policy and the real PostService on LocalDB. Only the
/// authentication scheme is a test one (header X-Test-Oid), because Entra tokens cannot be issued locally. These are
/// NOT requests against the application started with `dotnet run`.
/// </summary>
public sealed class PostsHttpTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "reunio-posts-http-" + Guid.NewGuid().ToString("N"));
    private TestApiHost _host = null!;

    private HttpClient Client => _host.Client;

    public async Task InitializeAsync()
    {
        await using (var db = database.NewContext())
        {
            await db.Posts.ExecuteDeleteAsync();
            await db.Users.ExecuteDeleteAsync();
        }

        _host = await TestApiHost.StartAsync(database.ConnectionString, _sandbox);
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();

        if (Directory.Exists(_sandbox))
        {
            Directory.Delete(_sandbox, recursive: true);
        }
    }

    // ---------- Helpers ----------

    private sealed record Person(string Subject, Guid Id);

    /// <summary>The first authenticated request of an identity creates its local user; this makes that happen and returns it.</summary>
    private async Task<Person> SignInAsync(string name)
    {
        var subject = $"http-{name}-{Guid.NewGuid():N}";
        using var response = await Send(HttpMethod.Get, "/api/posts?limit=1", subject);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var db = database.NewContext();
        var id = await db.Users.Where(user => user.ExternalUserId == subject).Select(user => user.Id).SingleAsync();
        return new Person(subject, id);
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, string? subject, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (subject is not null)
        {
            request.Headers.Add(TestApiHost.SubjectHeader, subject);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }

        return Client.SendAsync(request);
    }

    private async Task<Post> SeedAsync(Person author, Action<Post>? configure = null, int minutesAgo = 10)
    {
        var post = new Post
        {
            AuthorId = author.Id,
            Type = PostType.Lost,
            Species = AnimalSpecies.Dog,
            AnimalName = "Rex",
            Latitude = 44.4268,
            Longitude = 26.1025,
            IncidentAt = DateTimeOffset.UtcNow.AddDays(-1),
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo),
            UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo),
        };
        configure?.Invoke(post);

        await using var db = database.NewContext();
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;

    private async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string title)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)status, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(title, problem.RootElement.GetProperty("title").GetString());
    }

    // ---------- Authentication ----------

    [Theory]
    [InlineData("GET", "/api/posts")]
    [InlineData("GET", "/api/posts/mine")]
    [InlineData("GET", "/api/posts/saved")]
    [InlineData("GET", "/api/posts/00000000-0000-0000-0000-000000000001")]
    [InlineData("PUT", "/api/posts/00000000-0000-0000-0000-000000000001/save")]
    [InlineData("DELETE", "/api/posts/00000000-0000-0000-0000-000000000001/save")]
    [InlineData("POST", "/api/posts/00000000-0000-0000-0000-000000000001/resolve")]
    [InlineData("POST", "/api/posts/00000000-0000-0000-0000-000000000001/report")]
    public async Task Every_post_endpoint_requires_authentication(string method, string url)
    {
        using var response = await Send(new HttpMethod(method), url, subject: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---------- Feed ----------

    [Fact]
    public async Task The_feed_is_json_with_camel_case_names_and_enums_as_strings()
    {
        var author = await SignInAsync("author");
        var viewer = await SignInAsync("viewer");
        var post = await SeedAsync(author, p => p.Description = "Friendly");

        using var response = await Send(HttpMethod.Get, "/api/posts", viewer.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var raw = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var item = raw.RootElement.GetProperty("items")[0];
        Assert.Equal(post.Id, item.GetProperty("id").GetGuid());
        Assert.Equal("Lost", item.GetProperty("type").GetString());
        Assert.Equal("Active", item.GetProperty("status").GetString());
        Assert.Equal("Dog", item.GetProperty("species").GetString());
        Assert.Equal("Friendly", item.GetProperty("shortDescription").GetString());
        Assert.False(item.GetProperty("isSaved").GetBoolean());
        Assert.Equal(author.Id, item.GetProperty("author").GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, raw.RootElement.GetProperty("nextCursor").ValueKind);
        Assert.False(item.TryGetProperty("reports", out _)); // nothing internal
    }

    [Fact]
    public async Task The_feed_pages_over_http_with_the_returned_cursor()
    {
        var author = await SignInAsync("author");
        var viewer = await SignInAsync("viewer");
        var posts = new List<Post>();
        for (var minutes = 1; minutes <= 5; minutes++)
        {
            posts.Add(await SeedAsync(author, minutesAgo: minutes));
        }

        var seen = new List<Guid>();
        string? cursor = null;
        var requests = 0;
        do
        {
            var url = "/api/posts?limit=2" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
            using var response = await Send(HttpMethod.Get, url, viewer.Subject);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = await ReadAsync<CursorPageDto<PostSummaryDto>>(response);
            seen.AddRange(page.Items.Select(item => item.Id));
            cursor = page.NextCursor;
            requests++;
        }
        while (cursor is not null && requests < 10);

        Assert.Equal(3, requests);
        Assert.Equal(posts.Select(post => post.Id), seen);
    }

    [Fact]
    public async Task The_feed_filters_come_from_the_query_string()
    {
        var author = await SignInAsync("author");
        var viewer = await SignInAsync("viewer");
        var match = await SeedAsync(author, p =>
        {
            p.Type = PostType.Found;
            p.AnimalName = null;
            p.Species = AnimalSpecies.Cat;
            p.LocationDescription = "Cluj-Napoca";
            p.Breed = "Siamese";
        }, minutesAgo: 3);
        await SeedAsync(author, minutesAgo: 2); // a lost dog
        await SeedAsync(author, p => { p.Type = PostType.Found; p.AnimalName = null; p.Species = AnimalSpecies.Cat; p.LocationDescription = "Iași"; }, minutesAgo: 1);

        using var response = await Send(HttpMethod.Get,
            "/api/posts?type=Found&species=Cat&period=Last7Days&location=cluj&search=siam", viewer.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ReadAsync<CursorPageDto<PostSummaryDto>>(response);
        Assert.Equal([match.Id], page.Items.Select(item => item.Id));
    }

    [Theory]
    [InlineData("cursor=garbage")]
    [InlineData("limit=0")]
    [InlineData("limit=51")]
    [InlineData("type=Banana")]
    [InlineData("species=Dragon")]
    [InlineData("period=Yesterday")]
    public async Task A_bad_feed_query_is_a_400(string query)
    {
        var viewer = await SignInAsync("viewer");

        using var response = await Send(HttpMethod.Get, "/api/posts?" + query, viewer.Subject);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_syntactically_valid_but_unissued_cursor_is_a_400_problem_from_the_service()
    {
        var viewer = await SignInAsync("viewer");

        // Valid base64url, not something the server produced.
        using var response = await Send(HttpMethod.Get, "/api/posts?cursor=AAAA", viewer.Subject);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Bad request");
    }

    [Fact]
    public async Task Mine_lists_my_active_and_resolved_posts_only()
    {
        var me = await SignInAsync("me");
        var other = await SignInAsync("other");
        var active = await SeedAsync(me, minutesAgo: 1);
        var resolved = await SeedAsync(me, p => { p.Status = PostStatus.Resolved; p.ResolvedAt = DateTimeOffset.UtcNow; }, minutesAgo: 2);
        await SeedAsync(other, minutesAgo: 3);

        using var response = await Send(HttpMethod.Get, "/api/posts/mine", me.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ReadAsync<CursorPageDto<PostSummaryDto>>(response);
        Assert.Equal([active.Id, resolved.Id], page.Items.Select(item => item.Id));
    }

    // ---------- Details ----------

    [Fact]
    public async Task Details_over_http_include_the_flags_of_the_viewer()
    {
        var author = await SignInAsync("author");
        var viewer = await SignInAsync("viewer");
        var post = await SeedAsync(author, p => p.IdentifyingDetails = "Red collar");

        using var asViewer = await Send(HttpMethod.Get, $"/api/posts/{post.Id}", viewer.Subject);
        using var asAuthor = await Send(HttpMethod.Get, $"/api/posts/{post.Id}", author.Subject);

        Assert.Equal(HttpStatusCode.OK, asViewer.StatusCode);
        var forViewer = await ReadAsync<PostDetailsDto>(asViewer);
        var forAuthor = await ReadAsync<PostDetailsDto>(asAuthor);
        Assert.Equal("Red collar", forViewer.IdentifyingDetails);
        Assert.False(forViewer.IsOwner);
        Assert.True(forAuthor.IsOwner);
        Assert.Equal(0, forViewer.CommentCount);
    }

    [Fact]
    public async Task Details_of_a_missing_post_are_a_404_problem_and_a_malformed_id_does_not_match_a_route()
    {
        var viewer = await SignInAsync("viewer");

        using var missing = await Send(HttpMethod.Get, $"/api/posts/{Guid.NewGuid()}", viewer.Subject);
        using var malformed = await Send(HttpMethod.Get, "/api/posts/not-a-guid", viewer.Subject);

        await AssertProblemAsync(missing, HttpStatusCode.NotFound, "Not found");
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
    }

    // ---------- Save / unsave / saved list ----------

    [Fact]
    public async Task Saving_listing_and_unsaving_a_post_over_http()
    {
        var author = await SignInAsync("author");
        var me = await SignInAsync("me");
        var post = await SeedAsync(author);

        using var save = await Send(HttpMethod.Put, $"/api/posts/{post.Id}/save", me.Subject);
        using var saveAgain = await Send(HttpMethod.Put, $"/api/posts/{post.Id}/save", me.Subject);
        Assert.Equal(HttpStatusCode.NoContent, save.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, saveAgain.StatusCode);

        using var saved = await Send(HttpMethod.Get, "/api/posts/saved", me.Subject);
        var list = await ReadAsync<CursorPageDto<PostSummaryDto>>(saved);
        var item = Assert.Single(list.Items);
        Assert.Equal(post.Id, item.Id);
        Assert.True(item.IsSaved);

        using var elsewhere = await Send(HttpMethod.Get, "/api/posts/saved", author.Subject);
        Assert.Empty((await ReadAsync<CursorPageDto<PostSummaryDto>>(elsewhere)).Items); // bookmarks are private

        using var unsave = await Send(HttpMethod.Delete, $"/api/posts/{post.Id}/save", me.Subject);
        using var unsaveAgain = await Send(HttpMethod.Delete, $"/api/posts/{post.Id}/save", me.Subject);
        Assert.Equal(HttpStatusCode.NoContent, unsave.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, unsaveAgain.StatusCode);

        using var after = await Send(HttpMethod.Get, "/api/posts/saved", me.Subject);
        Assert.Empty((await ReadAsync<CursorPageDto<PostSummaryDto>>(after)).Items);
    }

    [Fact]
    public async Task Saving_or_unsaving_a_missing_post_is_a_404()
    {
        var me = await SignInAsync("me");

        using var save = await Send(HttpMethod.Put, $"/api/posts/{Guid.NewGuid()}/save", me.Subject);
        using var unsave = await Send(HttpMethod.Delete, $"/api/posts/{Guid.NewGuid()}/save", me.Subject);

        await AssertProblemAsync(save, HttpStatusCode.NotFound, "Not found");
        await AssertProblemAsync(unsave, HttpStatusCode.NotFound, "Not found");
    }

    // ---------- Resolve ----------

    [Fact]
    public async Task Resolving_over_http_is_for_the_author_only_and_is_idempotent()
    {
        var author = await SignInAsync("author");
        var stranger = await SignInAsync("stranger");
        var post = await SeedAsync(author);

        using var forbidden = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/resolve", stranger.Subject);
        await AssertProblemAsync(forbidden, HttpStatusCode.Forbidden, "Forbidden");

        using var resolved = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/resolve", author.Subject);
        using var again = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/resolve", author.Subject);
        Assert.Equal(HttpStatusCode.NoContent, resolved.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);

        using var details = await Send(HttpMethod.Get, $"/api/posts/{post.Id}", stranger.Subject);
        var body = await ReadAsync<PostDetailsDto>(details);
        Assert.Equal(PostStatus.Resolved, body.Status);
        Assert.NotNull(body.ResolvedAt);

        using var feed = await Send(HttpMethod.Get, "/api/posts", stranger.Subject);
        Assert.Empty((await ReadAsync<CursorPageDto<PostSummaryDto>>(feed)).Items);

        using var missing = await Send(HttpMethod.Post, $"/api/posts/{Guid.NewGuid()}/resolve", author.Subject);
        await AssertProblemAsync(missing, HttpStatusCode.NotFound, "Not found");
    }

    // ---------- Update ----------

    [Fact]
    public async Task Editing_over_http_returns_the_updated_details_and_is_for_the_author_only()
    {
        var author = await SignInAsync("author");
        var stranger = await SignInAsync("stranger");
        var post = await SeedAsync(author);
        object Body(string description, double latitude = 44.0) => new
        {
            species = "Dog",
            animalName = "Rex",
            description,
            latitude,
            longitude = 26.0,
            incidentAt = DateTimeOffset.UtcNow.AddHours(-2),
            isLocationApproximate = false,
        };

        using var ok = await Send(HttpMethod.Put, $"/api/posts/{post.Id}", author.Subject, Body("Edited"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var updated = await ReadAsync<PostDetailsDto>(ok);
        Assert.Equal("Edited", updated.Description);
        Assert.True(updated.IsOwner);

        using var forbidden = await Send(HttpMethod.Put, $"/api/posts/{post.Id}", stranger.Subject, Body("Hijacked"));
        await AssertProblemAsync(forbidden, HttpStatusCode.Forbidden, "Forbidden");

        using var invalid = await Send(HttpMethod.Put, $"/api/posts/{post.Id}", author.Subject, Body("Edited", latitude: 123));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var missing = await Send(HttpMethod.Put, $"/api/posts/{Guid.NewGuid()}", author.Subject, Body("Edited"));
        await AssertProblemAsync(missing, HttpStatusCode.NotFound, "Not found");

        await using var db = database.NewContext();
        Assert.Equal("Edited", (await db.Posts.AsNoTracking().SingleAsync(p => p.Id == post.Id)).Description);
    }

    [Fact]
    public async Task A_found_post_edit_with_a_name_is_a_400_from_the_cross_field_rules()
    {
        var author = await SignInAsync("author");
        var post = await SeedAsync(author, p => { p.Type = PostType.Found; p.AnimalName = null; });

        using var response = await Send(HttpMethod.Put, $"/api/posts/{post.Id}", author.Subject, new
        {
            species = "Dog",
            animalName = "Rex",
            latitude = 44.0,
            longitude = 26.0,
            incidentAt = DateTimeOffset.UtcNow.AddHours(-2),
        });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Bad request");
    }

    // ---------- Report ----------

    [Fact]
    public async Task Reporting_over_http_stores_one_report_and_answers_204_without_a_body()
    {
        var author = await SignInAsync("author");
        var reporter = await SignInAsync("reporter");
        var post = await SeedAsync(author);

        using var first = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/report", reporter.Subject, new { reason = "Spam" });
        using var second = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/report", reporter.Subject, new { reason = "Spam" });

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Empty(await first.Content.ReadAsStringAsync());

        await using var db = database.NewContext();
        var report = await db.PostReports.AsNoTracking().SingleAsync();
        Assert.Equal(reporter.Id, report.ReporterId);
        Assert.Equal(ReportReason.Spam, report.Reason);
    }

    [Fact]
    public async Task A_reporter_id_in_the_body_is_ignored_the_authenticated_user_is_the_reporter()
    {
        var author = await SignInAsync("author");
        var reporter = await SignInAsync("reporter");
        var victim = await SignInAsync("victim");
        var post = await SeedAsync(author);

        using var response = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/report", reporter.Subject,
            new { reason = "Spam", reporterId = victim.Id });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var db = database.NewContext();
        Assert.Equal(reporter.Id, (await db.PostReports.AsNoTracking().SingleAsync()).ReporterId);
    }

    [Fact]
    public async Task Invalid_reports_are_rejected_over_http()
    {
        var author = await SignInAsync("author");
        var reporter = await SignInAsync("reporter");
        var post = await SeedAsync(author);
        var url = $"/api/posts/{post.Id}/report";

        using var noDetails = await Send(HttpMethod.Post, url, reporter.Subject, new { reason = "Other" });
        using var noReason = await Send(HttpMethod.Post, url, reporter.Subject, new { details = "x" });
        using var unknownReason = await Send(HttpMethod.Post, url, reporter.Subject, new { reason = "Banana" });
        using var tooLong = await Send(HttpMethod.Post, url, reporter.Subject, new { reason = "Other", details = new string('x', 501) });
        using var own = await Send(HttpMethod.Post, url, author.Subject, new { reason = "Spam" });
        using var missing = await Send(HttpMethod.Post, $"/api/posts/{Guid.NewGuid()}/report", reporter.Subject, new { reason = "Spam" });

        Assert.Equal(HttpStatusCode.BadRequest, noDetails.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownReason.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        await AssertProblemAsync(own, HttpStatusCode.Forbidden, "Forbidden");
        await AssertProblemAsync(missing, HttpStatusCode.NotFound, "Not found");

        await using var db = database.NewContext();
        Assert.Equal(0, await db.PostReports.CountAsync());
    }
}
