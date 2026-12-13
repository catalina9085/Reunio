using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Notifications;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.Tests;

/// <summary>
/// TEST-HOST HTTP TESTS (see <see cref="TestApiHost"/>): real Kestrel, the real NotificationsController, JSON options,
/// model validation, exception mapping, the authorization fallback policy and the real NotificationService on LocalDB.
/// Only the authentication scheme is a test one (header X-Test-Oid), because Entra tokens cannot be issued locally.
/// These are NOT requests against the application started with `dotnet run`.
/// </summary>
public sealed class NotificationsHttpTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "reunio-notifications-http-" + Guid.NewGuid().ToString("N"));
    private TestApiHost _host = null!;

    private HttpClient Client => _host.Client;

    public async Task InitializeAsync()
    {
        await using (var db = database.NewContext())
        {
            await db.Notifications.ExecuteDeleteAsync();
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

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string title)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)status, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(title, problem.RootElement.GetProperty("title").GetString());
    }

    private async Task<Post> SeedPostAsync(Person author, Action<Post>? configure = null)
    {
        var post = new Post
        {
            AuthorId = author.Id,
            Type = PostType.Lost,
            Species = AnimalSpecies.Dog,
            AnimalName = "Rex",
            Description = "Friendly, red collar",
            Latitude = 44.4268,
            Longitude = 26.1025,
            IncidentAt = DateTimeOffset.UtcNow.AddDays(-1),
            CreatedAt = DateTimeOffset.UtcNow.AddHours(-2),
            UpdatedAt = DateTimeOffset.UtcNow.AddHours(-2),
        };
        configure?.Invoke(post);

        await using var db = database.NewContext();
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post;
    }

    private async Task<Notification> SeedNotificationAsync(
        Person recipient, Post post, int minutesAgo, Post? related = null, DateTimeOffset? readAt = null)
    {
        var notification = new Notification
        {
            RecipientId = recipient.Id,
            Type = related is null ? NotificationType.Activity : NotificationType.PossibleMatch,
            PostId = post.Id,
            RelatedPostId = related?.Id,
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo),
            ReadAt = readAt,
        };

        await using var db = database.NewContext();
        db.Notifications.Add(notification);
        await db.SaveChangesAsync();
        return notification;
    }

    // ---------- Authentication and routes ----------

    [Theory]
    [InlineData("GET", "/api/notifications")]
    [InlineData("GET", "/api/notifications/unread-count")]
    [InlineData("POST", "/api/notifications/read-all")]
    [InlineData("POST", "/api/notifications/00000000-0000-0000-0000-000000000001/read")]
    public async Task Every_notification_endpoint_requires_authentication(string method, string url)
    {
        using var response = await Send(new HttpMethod(method), url, subject: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_token_without_a_subject_cannot_list_notifications()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/notifications");
        request.Headers.Add(TestApiHost.NoSubjectHeader, "1");

        using var response = await Client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Unauthorized");
    }

    [Theory]
    [InlineData("DELETE", "/api/notifications")]
    [InlineData("PUT", "/api/notifications")]
    [InlineData("PATCH", "/api/notifications")]
    [InlineData("POST", "/api/notifications")]
    [InlineData("GET", "/api/notifications/read-all")]
    [InlineData("PUT", "/api/notifications/read-all")]
    [InlineData("DELETE", "/api/notifications/read-all")]
    [InlineData("PUT", "/api/notifications/00000000-0000-0000-0000-000000000001/read")]
    public async Task A_different_method_on_an_existing_path_is_not_allowed(string method, string url)
    {
        // The path belongs to one of the four contract routes. Another verb is 405, not a new endpoint.
        var me = await SignInAsync("me");

        using var response = await Send(new HttpMethod(method), url, me.Subject);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/notifications/00000000-0000-0000-0000-000000000001")]
    [InlineData("DELETE", "/api/notifications/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/notifications/not-a-guid/read")]
    [InlineData("GET", "/api/notifications/unread")]
    [InlineData("POST", "/api/notifications/00000000-0000-0000-0000-000000000001")]
    public async Task Paths_outside_the_contract_are_not_found(string method, string url)
    {
        var me = await SignInAsync("me");

        using var response = await Send(new HttpMethod(method), url, me.Subject);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- Listing ----------

    [Fact]
    public async Task The_list_is_json_newest_first_with_camel_case_names_and_enums_as_strings()
    {
        var me = await SignInAsync("me");
        var author = await SignInAsync("author");
        var post = await SeedPostAsync(author, candidate => candidate.Description = "Small dark dog");
        var older = await SeedNotificationAsync(me, post, minutesAgo: 20);
        var newer = await SeedNotificationAsync(me, post, minutesAgo: 5);

        using var response = await Send(HttpMethod.Get, "/api/notifications", me.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        using var raw = JsonDocument.Parse(body);
        var items = raw.RootElement.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal(newer.Id, items[0].GetProperty("id").GetGuid());
        Assert.Equal(older.Id, items[1].GetProperty("id").GetGuid());
        Assert.Equal("Activity", items[0].GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("readAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("relatedPost").ValueKind);
        Assert.Equal(post.Id, items[0].GetProperty("post").GetProperty("id").GetGuid());
        Assert.Equal("Lost", items[0].GetProperty("post").GetProperty("type").GetString());
        Assert.Equal("Test person", items[0].GetProperty("post").GetProperty("author").GetProperty("displayName").GetString());
        Assert.False(items[0].GetProperty("post").GetProperty("author").TryGetProperty("email", out _));
        Assert.False(body.Contains("example.test", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(JsonValueKind.Null, raw.RootElement.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task A_user_cannot_see_another_users_notifications()
    {
        var me = await SignInAsync("me");
        var other = await SignInAsync("other");
        var post = await SeedPostAsync(other);
        await SeedNotificationAsync(other, post, minutesAgo: 1);

        using var response = await Send(HttpMethod.Get, "/api/notifications", me.Subject);

        var page = await ReadAsync<CursorPageDto<NotificationDto>>(response);
        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task An_empty_list_is_an_empty_page()
    {
        var me = await SignInAsync("me");

        using var response = await Send(HttpMethod.Get, "/api/notifications", me.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ReadAsync<CursorPageDto<NotificationDto>>(response);
        Assert.Empty(page.Items);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task Notifications_page_over_http_with_the_returned_cursor()
    {
        var me = await SignInAsync("me");
        var post = await SeedPostAsync(me);
        var seeded = new List<Notification>();
        for (var minutes = 1; minutes <= 5; minutes++)
        {
            seeded.Add(await SeedNotificationAsync(me, post, minutes));
        }

        var seen = new List<Guid>();
        string? cursor = null;
        var requests = 0;
        do
        {
            var query = "?limit=2" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
            using var response = await Send(HttpMethod.Get, "/api/notifications" + query, me.Subject);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = await ReadAsync<CursorPageDto<NotificationDto>>(response);
            seen.AddRange(page.Items.Select(item => item.Id));
            cursor = page.NextCursor;
            requests++;
        }
        while (cursor is not null && requests < 10);

        Assert.Equal(3, requests);
        Assert.Equal(seeded.Select(item => item.Id), seen); // minutesAgo 1 is inserted first and is the newest
    }

    [Theory]
    [InlineData("cursor=garbage")]
    [InlineData("cursor=AAAA")]
    [InlineData("limit=0")]
    [InlineData("limit=51")]
    [InlineData("limit=abc")]
    public async Task A_bad_paging_query_is_a_400(string query)
    {
        var me = await SignInAsync("me");

        using var response = await Send(HttpMethod.Get, "/api/notifications?" + query, me.Subject);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_syntactically_valid_but_unissued_cursor_is_a_400_problem_from_the_service()
    {
        var me = await SignInAsync("me");

        using var response = await Send(HttpMethod.Get, "/api/notifications?cursor=AAAA", me.Subject);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Bad request");
    }

    [Fact]
    public async Task The_unread_count_is_a_json_number_for_the_caller_only()
    {
        var me = await SignInAsync("me");
        var other = await SignInAsync("other");
        var post = await SeedPostAsync(me);
        await SeedNotificationAsync(me, post, minutesAgo: 2);
        await SeedNotificationAsync(me, post, minutesAgo: 1, readAt: DateTimeOffset.UtcNow);
        await SeedNotificationAsync(other, post, minutesAgo: 1);

        using var response = await Send(HttpMethod.Get, "/api/notifications/unread-count", me.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("1", body.Trim());
        Assert.DoesNotContain("{", body);
    }

    // ---------- Mark read ----------

    [Fact]
    public async Task Marking_your_notification_is_204_and_a_second_time_keeps_the_first_ReadAt()
    {
        var me = await SignInAsync("me");
        var post = await SeedPostAsync(me);
        var notification = await SeedNotificationAsync(me, post, minutesAgo: 3);

        using var first = await Send(HttpMethod.Post, $"/api/notifications/{notification.Id}/read", me.Subject);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(0, first.Content.Headers.ContentLength.GetValueOrDefault());

        DateTimeOffset readAt;
        await using (var db = database.NewContext())
        {
            readAt = (await db.Notifications.AsNoTracking().SingleAsync()).ReadAt!.Value;
        }

        using var second = await Send(HttpMethod.Post, $"/api/notifications/{notification.Id}/read", me.Subject);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);

        await using var after = database.NewContext();
        Assert.Equal(readAt, (await after.Notifications.AsNoTracking().SingleAsync()).ReadAt);
        Assert.Equal(PostStatus.Active, (await after.Posts.AsNoTracking().SingleAsync()).Status);

        using var count = await Send(HttpMethod.Get, "/api/notifications/unread-count", me.Subject);
        Assert.Equal("0", (await count.Content.ReadAsStringAsync()).Trim());
    }

    [Fact]
    public async Task Marking_a_missing_notification_is_a_404_problem()
    {
        var me = await SignInAsync("me");

        using var response = await Send(HttpMethod.Post, $"/api/notifications/{Guid.NewGuid()}/read", me.Subject);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(404, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Not found", problem.RootElement.GetProperty("title").GetString());
        Assert.Equal("The notification was not found.", problem.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Marking_someone_elses_notification_is_a_404_and_leaves_it_unread()
    {
        var me = await SignInAsync("me");
        var other = await SignInAsync("other");
        var post = await SeedPostAsync(other);
        var notification = await SeedNotificationAsync(other, post, minutesAgo: 2);

        using var response = await Send(HttpMethod.Post, $"/api/notifications/{notification.Id}/read", me.Subject);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Not found");
        await using var db = database.NewContext();
        Assert.Null((await db.Notifications.AsNoTracking().SingleAsync()).ReadAt);
    }

    [Fact]
    public async Task Marking_all_reads_only_the_callers_unread_rows()
    {
        var me = await SignInAsync("me");
        var other = await SignInAsync("other");
        var post = await SeedPostAsync(me);
        var kept = new DateTimeOffset(2020, 6, 1, 8, 0, 0, TimeSpan.Zero);
        var already = await SeedNotificationAsync(me, post, minutesAgo: 30, readAt: kept);
        var unread = await SeedNotificationAsync(me, post, minutesAgo: 5);
        var foreign = await SeedNotificationAsync(other, post, minutesAgo: 1);

        using var response = await Send(HttpMethod.Post, "/api/notifications/read-all", me.Subject);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await using var db = database.NewContext();
        var stored = await db.Notifications.AsNoTracking().ToListAsync();
        Assert.Equal(kept, stored.Single(item => item.Id == already.Id).ReadAt);
        Assert.NotNull(stored.Single(item => item.Id == unread.Id).ReadAt);
        Assert.Null(stored.Single(item => item.Id == foreign.Id).ReadAt);
    }

    [Fact]
    public async Task Marking_all_when_nothing_is_unread_is_still_204()
    {
        var me = await SignInAsync("me");

        using var response = await Send(HttpMethod.Post, "/api/notifications/read-all", me.Subject);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // ---------- Creation through the existing comment and resolve routes ----------

    [Fact]
    public async Task Commenting_on_someone_elses_post_creates_an_activity_notification_the_commenter_does_not_see()
    {
        var owner = await SignInAsync("owner");
        var commenter = await SignInAsync("commenter");
        var post = await SeedPostAsync(owner);

        using var added = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/comments", commenter.Subject, new { text = "  Seen nearby  " });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);

        using var owners = await Send(HttpMethod.Get, "/api/notifications", owner.Subject);
        using var commenters = await Send(HttpMethod.Get, "/api/notifications", commenter.Subject);
        using var count = await Send(HttpMethod.Get, "/api/notifications/unread-count", owner.Subject);

        var page = await ReadAsync<CursorPageDto<NotificationDto>>(owners);
        var item = Assert.Single(page.Items);
        Assert.Equal(NotificationType.Activity, item.Type);
        Assert.Equal(post.Id, item.Post.Id);
        Assert.Null(item.RelatedPost);
        Assert.Null(item.ReadAt);
        Assert.Empty((await ReadAsync<CursorPageDto<NotificationDto>>(commenters)).Items);
        Assert.Equal("1", (await count.Content.ReadAsStringAsync()).Trim());
    }

    [Fact]
    public async Task Commenting_on_your_own_post_creates_no_notification()
    {
        var owner = await SignInAsync("owner");
        var post = await SeedPostAsync(owner);

        using var added = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/comments", owner.Subject, new { text = "Still missing" });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);

        using var list = await Send(HttpMethod.Get, "/api/notifications", owner.Subject);
        using var count = await Send(HttpMethod.Get, "/api/notifications/unread-count", owner.Subject);

        Assert.Empty((await ReadAsync<CursorPageDto<NotificationDto>>(list)).Items);
        Assert.Equal("0", (await count.Content.ReadAsStringAsync()).Trim());
    }

    [Fact]
    public async Task An_owner_who_turned_activity_off_gets_the_comment_and_no_notification()
    {
        var owner = await SignInAsync("owner");
        var commenter = await SignInAsync("commenter");
        var post = await SeedPostAsync(owner);
        await using (var db = database.NewContext())
        {
            var row = await db.Users.SingleAsync(user => user.Id == owner.Id);
            row.NotifyActivity = false;
            await db.SaveChangesAsync();
        }

        using var added = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/comments", commenter.Subject, new { text = "Hello" });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);

        using var list = await Send(HttpMethod.Get, "/api/notifications", owner.Subject);
        Assert.Empty((await ReadAsync<CursorPageDto<NotificationDto>>(list)).Items);
        await using var check = database.NewContext();
        Assert.Equal(1, await check.Comments.CountAsync());
    }

    [Fact]
    public async Task Resolving_a_post_creates_no_report_update_for_the_author_or_a_commenter()
    {
        var owner = await SignInAsync("owner");
        var commenter = await SignInAsync("commenter");
        var post = await SeedPostAsync(owner);

        using var commented = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/comments", commenter.Subject, new { text = "Any news?" });
        Assert.Equal(HttpStatusCode.OK, commented.StatusCode);
        using var resolved = await Send(HttpMethod.Post, $"/api/posts/{post.Id}/resolve", owner.Subject);
        Assert.Equal(HttpStatusCode.NoContent, resolved.StatusCode);

        await using var db = database.NewContext();
        var types = await db.Notifications.AsNoTracking().Select(notification => notification.Type).ToListAsync();
        Assert.Equal([NotificationType.Activity], types);
        Assert.Equal(owner.Id, await db.Notifications.Select(notification => notification.RecipientId).SingleAsync());

        using var commenterList = await Send(HttpMethod.Get, "/api/notifications", commenter.Subject);
        Assert.Empty((await ReadAsync<CursorPageDto<NotificationDto>>(commenterList)).Items);
    }
}
