using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.DTOs.Users;
using Reunio.Api.Integrations.Storage;
using Reunio.Api.Models;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.Tests;

/// <summary>
/// TEST-HOST HTTP TESTS (see <see cref="TestApiHost"/>): real Kestrel, the real UsersController, JSON options,
/// model validation, exception mapping, the authorization fallback policy and the real UserService on LocalDB.
/// Only the authentication scheme is a test one (header X-Test-Oid), because Entra tokens cannot be issued locally.
/// These are NOT requests against the application started with `dotnet run`.
/// </summary>
public sealed class UsersHttpTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "reunio-users-http-" + Guid.NewGuid().ToString("N"));
    private TestApiHost _host = null!;

    private HttpClient Client => _host.Client;

    public async Task InitializeAsync()
    {
        await using (var db = database.NewContext())
        {
            await db.Notifications.ExecuteDeleteAsync();
            await db.SavedPosts.ExecuteDeleteAsync();
            await db.PostReports.ExecuteDeleteAsync();
            await db.Comments.ExecuteDeleteAsync();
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
        using var response = await Send(HttpMethod.Get, "/api/users/me", subject);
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

    private Task<HttpResponseMessage> SendRaw(HttpMethod method, string url, string? subject, string body, string mediaType)
    {
        var request = new HttpRequestMessage(method, url)
        {
            Content = new StringContent(body, Encoding.UTF8, mediaType),
        };
        if (subject is not null)
        {
            request.Headers.Add(TestApiHost.SubjectHeader, subject);
        }

        return Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> UpdateProfileAsync(
        string subject,
        string? displayName,
        bool? remove = null,
        byte[]? photo = null,
        string fileName = "avatar.jpg",
        string contentType = "application/octet-stream",
        params (string Name, string Value)[] extra)
    {
        var content = new MultipartFormDataContent();
        if (displayName is not null)
        {
            content.Add(new StringContent(displayName), "displayName");
        }

        if (remove is not null)
        {
            content.Add(new StringContent(remove.Value ? "true" : "false"), "removeProfileImage");
        }

        foreach (var (name, value) in extra)
        {
            content.Add(new StringContent(value), name);
        }

        if (photo is not null)
        {
            var file = new ByteArrayContent(photo);
            file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            content.Add(file, "profileImage", fileName);
        }

        var request = new HttpRequestMessage(HttpMethod.Put, "/api/users/me") { Content = content };
        request.Headers.Add(TestApiHost.SubjectHeader, subject);
        return Client.SendAsync(request);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;

    private static async Task AssertProblemAsync(
        HttpResponseMessage response, HttpStatusCode status, string title, string? detail = null)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)status, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(title, problem.RootElement.GetProperty("title").GetString());
        if (detail is not null)
        {
            Assert.Equal(detail, problem.RootElement.GetProperty("detail").GetString());
        }
    }

    private async Task<User> ReloadAsync(Guid id)
    {
        await using var db = database.NewContext();
        return await db.Users.AsNoTracking().SingleAsync(user => user.Id == id);
    }

    private string[] StoredFiles()
    {
        var root = Path.Combine(_sandbox, "blobs");
        return Directory.Exists(root)
            ? Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : [];
    }

    // ---------- Authentication and routes ----------

    [Theory]
    [InlineData("GET", "/api/users/me")]
    [InlineData("PUT", "/api/users/me")]
    [InlineData("DELETE", "/api/users/me")]
    [InlineData("PUT", "/api/users/me/notification-preferences")]
    public async Task The_profile_requires_authentication(string method, string url)
    {
        using var response = await Send(new HttpMethod(method), url, subject: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/users/me")]
    [InlineData("DELETE", "/api/users/me")]
    public async Task A_token_without_a_subject_cannot_use_the_profile(string method, string url)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        request.Headers.Add(TestApiHost.NoSubjectHeader, "1");

        using var response = await Client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Unauthorized");
    }

    [Theory]
    [InlineData("POST", "/api/users/me")]
    [InlineData("PATCH", "/api/users/me")]
    public async Task A_different_method_on_the_profile_is_not_allowed(string method, string url)
    {
        var me = await SignInAsync("me");

        using var response = await Send(new HttpMethod(method), url, me.Subject);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/users")]
    [InlineData("GET", "/api/users/00000000-0000-0000-0000-000000000001")]
    [InlineData("PUT", "/api/users/me/email")]
    [InlineData("PUT", "/api/users/me/external-id")]
    [InlineData("GET", "/api/users/me/notification-preferences")]
    [InlineData("DELETE", "/api/users/me/notification-preferences")]
    [InlineData("POST", "/api/users/me/notification-preferences")]
    public async Task Paths_outside_the_contract_are_not_available(string method, string url)
    {
        var me = await SignInAsync("me");

        using var response = await Send(new HttpMethod(method), url, me.Subject);

        Assert.True(
            response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
            $"Expected 404 or 405 for {method} {url}, got {(int)response.StatusCode}.");
    }

    // ---------- JSON ----------

    [Fact]
    public async Task The_profile_is_json_with_camel_case_names_and_only_the_owners_fields()
    {
        var me = await SignInAsync("me");
        var other = await SignInAsync("other");
        await using (var db = database.NewContext())
        {
            var row = await db.Users.SingleAsync(user => user.Id == me.Id);
            row.Email = "ada@example.com";
            await db.SaveChangesAsync();
            var theirs = await db.Users.SingleAsync(user => user.Id == other.Id);
            theirs.Email = "other-private@example.com";
            await db.SaveChangesAsync();
        }

        using var response = await Send(HttpMethod.Get, "/api/users/me", me.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        var profile = JsonSerializer.Deserialize<UserProfileDto>(body, Json)!;
        Assert.Equal(me.Id, profile.Id);
        Assert.Equal("Test person", profile.DisplayName);
        Assert.Equal("ada@example.com", profile.Email);
        Assert.Null(profile.ProfileImageUrl);
        Assert.True(profile.NotificationPreferences.PossibleMatches);
        Assert.True(profile.NotificationPreferences.ReportUpdates);
        Assert.True(profile.NotificationPreferences.Activity);

        using var raw = JsonDocument.Parse(body);
        var root = raw.RootElement;
        Assert.Equal(me.Id.ToString(), root.GetProperty("id").GetString());
        Assert.Equal("ada@example.com", root.GetProperty("email").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("profileImageUrl").ValueKind);
        Assert.True(root.GetProperty("notificationPreferences").GetProperty("possibleMatches").GetBoolean());
        Assert.False(root.TryGetProperty("externalUserId", out _));
        Assert.False(root.TryGetProperty("profileImageBlobName", out _));
        Assert.False(root.TryGetProperty("deletedAt", out _));
        Assert.False(root.TryGetProperty("notifyPossibleMatches", out _));
        Assert.DoesNotContain("other-private@example.com", body);

        using var second = await Send(HttpMethod.Get, "/api/users/me", me.Subject);
        Assert.Equal(me.Id, (await ReadAsync<UserProfileDto>(second)).Id);
    }

    // ---------- Updates and validation ----------

    [Fact]
    public async Task Updating_the_display_name_returns_the_profile_and_ignores_protected_fields()
    {
        var me = await SignInAsync("me");
        await using (var db = database.NewContext())
        {
            var stored = await db.Users.SingleAsync(user => user.Id == me.Id);
            stored.Email = "ada@example.com";
            stored.NotifyActivity = false;
            await db.SaveChangesAsync();
        }

        using var response = await UpdateProfileAsync(
            me.Subject,
            "  Ada Lovelace  ",
            extra:
            [
                ("externalUserId", "hacked"),
                ("email", "evil@example.com"),
                ("id", Guid.NewGuid().ToString()),
                ("notifyPossibleMatches", "false"),
            ]);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await ReadAsync<UserProfileDto>(response);
        Assert.Equal("Ada Lovelace", profile.DisplayName);
        Assert.Equal("ada@example.com", profile.Email);
        Assert.Equal(me.Id, profile.Id);
        Assert.True(profile.NotificationPreferences.PossibleMatches);
        Assert.False(profile.NotificationPreferences.Activity);

        var row = await ReloadAsync(me.Id);
        Assert.Equal(me.Subject, row.ExternalUserId);
        Assert.Equal("ada@example.com", row.Email);
        Assert.False(row.NotifyActivity);
        Assert.Null(row.DeletedAt);
    }

    [Fact]
    public async Task A_json_body_is_not_accepted_for_the_profile_update()
    {
        var me = await SignInAsync("me");

        using var response = await SendRaw(
            HttpMethod.Put, "/api/users/me", me.Subject, """{"displayName":"Ada"}""", "application/json");

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal("Test person", (await ReloadAsync(me.Id)).DisplayName);
    }

    [Fact]
    public async Task A_form_without_a_display_name_is_a_400_and_stores_nothing()
    {
        var me = await SignInAsync("me");

        using var response = await UpdateProfileAsync(me.Subject, displayName: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Test person", (await ReloadAsync(me.Id)).DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    public async Task An_empty_or_too_short_display_name_is_a_400_and_stores_nothing(string displayName)
    {
        var me = await SignInAsync("me");

        using var response = await UpdateProfileAsync(me.Subject, displayName);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("DisplayName", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Test person", (await ReloadAsync(me.Id)).DisplayName);
    }

    [Fact]
    public async Task A_name_that_only_becomes_too_short_after_trimming_is_a_bad_request_from_the_service()
    {
        var me = await SignInAsync("me");

        using var response = await UpdateProfileAsync(me.Subject, "  A  ");

        await AssertProblemAsync(
            response,
            HttpStatusCode.BadRequest,
            "Bad request",
            "The display name must be between 2 and 100 characters.");
        Assert.Equal("Test person", (await ReloadAsync(me.Id)).DisplayName);
    }

    [Fact]
    public async Task The_maximum_length_is_accepted_and_one_character_more_is_a_400()
    {
        var me = await SignInAsync("me");
        var longest = new string('a', ValidationLimits.DisplayName);

        using var ok = await UpdateProfileAsync(me.Subject, longest);
        using var tooLong = await UpdateProfileAsync(me.Subject, longest + "b");

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(longest, (await ReloadAsync(me.Id)).DisplayName);
    }

    [Fact]
    public async Task A_display_name_with_a_control_character_is_a_bad_request_and_stores_nothing()
    {
        var me = await SignInAsync("me");

        using var response = await UpdateProfileAsync(me.Subject, "Ada\nLovelace");

        await AssertProblemAsync(
            response,
            HttpStatusCode.BadRequest,
            "Bad request",
            "The display name contains characters that are not allowed.");
        Assert.Equal("Test person", (await ReloadAsync(me.Id)).DisplayName);
    }

    [Fact]
    public async Task A_profile_photo_is_stored_by_its_signature_and_served_as_a_read_url()
    {
        var me = await SignInAsync("me");
        var before = StoredFiles();

        using var response = await UpdateProfileAsync(
            me.Subject,
            "Ada",
            photo: TestFiles.Jpeg(4),
            fileName: "../../secret.png",
            contentType: "text/plain");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await ReadAsync<UserProfileDto>(response);
        Assert.Equal("Ada", profile.DisplayName);
        Assert.NotNull(profile.ProfileImageUrl);
        Assert.StartsWith("http://localhost:5000" + LocalFileBlobStorage.ReadRoute + "/", profile.ProfileImageUrl, StringComparison.Ordinal);

        var row = await ReloadAsync(me.Id);
        Assert.NotNull(row.ProfileImageBlobName);
        Assert.StartsWith($"profiles/{me.Id:N}/", row.ProfileImageBlobName, StringComparison.Ordinal);
        Assert.EndsWith(".jpg", row.ProfileImageBlobName, StringComparison.Ordinal);
        Assert.DoesNotContain("..", row.ProfileImageBlobName, StringComparison.Ordinal);

        var created = StoredFiles().Except(before).ToArray();
        var file = Assert.Single(created);
        Assert.Contains("profile-images", file, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("post-images", file, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(await TestFiles.SanitizedAsync(TestFiles.Jpeg(4)), await File.ReadAllBytesAsync(file));
    }

    [Fact]
    public async Task A_non_image_is_a_400_and_removes_nothing()
    {
        var me = await SignInAsync("me");
        var before = StoredFiles();

        using var response = await UpdateProfileAsync(me.Subject, "Ada", photo: "hello"u8.ToArray(), fileName: "notes.jpg");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("JPEG, PNG or WebP", await response.Content.ReadAsStringAsync());
        Assert.Equal("Test person", (await ReloadAsync(me.Id)).DisplayName);
        Assert.Equal(before, StoredFiles());
    }

    [Fact]
    public async Task Removing_the_photo_clears_the_url_and_the_file()
    {
        var me = await SignInAsync("me");
        var before = StoredFiles();
        using (var uploaded = await UpdateProfileAsync(me.Subject, "Ada", photo: TestFiles.Jpeg(5)))
        {
            Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
        }

        var uploadedFiles = StoredFiles().Except(before).ToArray();
        Assert.Single(uploadedFiles);

        using var response = await UpdateProfileAsync(me.Subject, "Ada", remove: true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null((await ReadAsync<UserProfileDto>(response)).ProfileImageUrl);
        Assert.Null((await ReloadAsync(me.Id)).ProfileImageBlobName);
        Assert.Equal(before, StoredFiles());
    }

    [Fact]
    public async Task Uploading_and_removing_in_the_same_request_is_a_400()
    {
        var me = await SignInAsync("me");
        var before = StoredFiles();

        using var response = await UpdateProfileAsync(me.Subject, "Ada", remove: true, photo: TestFiles.Jpeg(6));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Bad request");
        Assert.Equal("Test person", (await ReloadAsync(me.Id)).DisplayName);
        Assert.Equal(before, StoredFiles());
    }

    [Fact]
    public async Task One_user_cannot_change_another_users_profile()
    {
        var me = await SignInAsync("me");
        var other = await SignInAsync("other");
        await using (var db = database.NewContext())
        {
            var row = await db.Users.SingleAsync(user => user.Id == other.Id);
            row.Email = "other-private@example.com";
            await db.SaveChangesAsync();
        }

        using var response = await UpdateProfileAsync(me.Subject, "Ada");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var theirs = await Send(HttpMethod.Get, "/api/users/me", other.Subject);
        var profile = await ReadAsync<UserProfileDto>(theirs);
        Assert.Equal(other.Id, profile.Id);
        Assert.Equal("Test person", profile.DisplayName);
        Assert.Equal("other-private@example.com", profile.Email);
        Assert.Equal("Test person", (await ReloadAsync(other.Id)).DisplayName);
        Assert.Equal(other.Subject, (await ReloadAsync(other.Id)).ExternalUserId);
    }

    // ---------- Notification preferences ----------

    [Fact]
    public async Task Notification_preferences_round_trip_in_json_and_do_not_change_the_profile()
    {
        var me = await SignInAsync("me");
        using (var renamed = await UpdateProfileAsync(me.Subject, "Ada"))
        {
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        }

        using var response = await Send(
            HttpMethod.Put,
            "/api/users/me/notification-preferences",
            me.Subject,
            new { possibleMatches = false, reportUpdates = true, activity = false, email = "evil@example.com", externalUserId = "hacked" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        var saved = JsonSerializer.Deserialize<NotificationPreferencesDto>(body, Json)!;
        Assert.False(saved.PossibleMatches);
        Assert.True(saved.ReportUpdates);
        Assert.False(saved.Activity);

        using var raw = JsonDocument.Parse(body);
        Assert.False(raw.RootElement.GetProperty("possibleMatches").GetBoolean());
        Assert.False(raw.RootElement.TryGetProperty("email", out _));
        Assert.False(raw.RootElement.TryGetProperty("externalUserId", out _));

        var row = await ReloadAsync(me.Id);
        Assert.Equal("Ada", row.DisplayName);
        Assert.Equal(me.Subject, row.ExternalUserId);
        Assert.False(row.NotifyPossibleMatches);
        Assert.True(row.NotifyReportUpdates);
        Assert.False(row.NotifyActivity);

        using var profileResponse = await Send(HttpMethod.Get, "/api/users/me", me.Subject);
        var profile = await ReadAsync<UserProfileDto>(profileResponse);
        Assert.False(profile.NotificationPreferences.PossibleMatches);
        Assert.True(profile.NotificationPreferences.ReportUpdates);
        Assert.False(profile.NotificationPreferences.Activity);
        Assert.Equal("Ada", profile.DisplayName);
    }

    [Fact]
    public async Task Changing_preferences_does_not_change_another_user()
    {
        var me = await SignInAsync("me");
        var other = await SignInAsync("other");

        using var response = await Send(
            HttpMethod.Put,
            "/api/users/me/notification-preferences",
            me.Subject,
            new { possibleMatches = false, reportUpdates = false, activity = false });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var row = await ReloadAsync(other.Id);
        Assert.True(row.NotifyPossibleMatches);
        Assert.True(row.NotifyReportUpdates);
        Assert.True(row.NotifyActivity);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"possibleMatches\":\"yes\"}")]
    [InlineData("")]
    public async Task A_malformed_preference_body_is_a_400_and_stores_nothing(string json)
    {
        var me = await SignInAsync("me");

        using var response = await SendRaw(
            HttpMethod.Put, "/api/users/me/notification-preferences", me.Subject, json, "application/json");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var row = await ReloadAsync(me.Id);
        Assert.True(row.NotifyPossibleMatches);
        Assert.True(row.NotifyReportUpdates);
        Assert.True(row.NotifyActivity);
    }

    [Fact]
    public async Task A_later_profile_edit_keeps_the_saved_preferences()
    {
        var me = await SignInAsync("me");
        using var prefs = await Send(
            HttpMethod.Put,
            "/api/users/me/notification-preferences",
            me.Subject,
            new { possibleMatches = false, reportUpdates = false, activity = true });
        Assert.Equal(HttpStatusCode.OK, prefs.StatusCode);

        using var renamed = await UpdateProfileAsync(me.Subject, "Ada");
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);

        var profile = await ReadAsync<UserProfileDto>(renamed);
        Assert.Equal("Ada", profile.DisplayName);
        Assert.False(profile.NotificationPreferences.PossibleMatches);
        Assert.False(profile.NotificationPreferences.ReportUpdates);
        Assert.True(profile.NotificationPreferences.Activity);
    }

    // ---------- Deletion ----------

    [Fact]
    public async Task Deleting_the_account_anonymizes_it_and_the_same_token_starts_a_new_profile()
    {
        var me = await SignInAsync("me");
        var post = new Post
        {
            AuthorId = me.Id,
            Type = PostType.Lost,
            Species = AnimalSpecies.Dog,
            AnimalName = "Rex",
            Latitude = 44.4,
            Longitude = 26.1,
            IncidentAt = DateTimeOffset.UtcNow.AddDays(-1),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        await using (var db = database.NewContext())
        {
            db.Posts.Add(post);
            await db.SaveChangesAsync();
        }

        using var response = await Send(HttpMethod.Delete, "/api/users/me", me.Subject);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());

        var anonymized = await ReloadAsync(me.Id);
        Assert.Equal($"deleted:{me.Id:N}", anonymized.ExternalUserId);
        Assert.Equal("Deleted user", anonymized.DisplayName);
        Assert.Null(anonymized.Email);
        Assert.NotNull(anonymized.DeletedAt);

        await using (var db = database.NewContext())
        {
            Assert.Equal(me.Id, await db.Posts.Where(item => item.Id == post.Id).Select(item => item.AuthorId).SingleAsync());
        }

        using var again = await Send(HttpMethod.Get, "/api/users/me", me.Subject);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var fresh = await ReadAsync<UserProfileDto>(again);
        Assert.NotEqual(me.Id, fresh.Id);
        Assert.Equal("Test person", fresh.DisplayName);
        Assert.Null(fresh.Email);

        await using var check = database.NewContext();
        Assert.Equal(1, await check.Users.CountAsync(user => user.ExternalUserId == me.Subject));
        Assert.Equal(1, await check.Users.CountAsync(user => user.Id == me.Id && user.DeletedAt != null));
    }

    [Fact]
    public async Task An_already_deleted_identity_is_forbidden_and_the_row_stays_as_it_was()
    {
        var me = await SignInAsync("me");
        DateTimeOffset deletedAt;
        await using (var db = database.NewContext())
        {
            var stored = await db.Users.SingleAsync(user => user.Id == me.Id);
            stored.DeletedAt = DateTimeOffset.UtcNow;
            deletedAt = stored.DeletedAt.Value;
            await db.SaveChangesAsync();
        }

        using var get = await Send(HttpMethod.Get, "/api/users/me", me.Subject);
        using var update = await UpdateProfileAsync(me.Subject, "Ada");
        using var prefs = await Send(
            HttpMethod.Put,
            "/api/users/me/notification-preferences",
            me.Subject,
            new { possibleMatches = false, reportUpdates = false, activity = false });
        using var delete = await Send(HttpMethod.Delete, "/api/users/me", me.Subject);

        await AssertProblemAsync(get, HttpStatusCode.Forbidden, "Forbidden", "This account has been deleted.");
        await AssertProblemAsync(update, HttpStatusCode.Forbidden, "Forbidden", "This account has been deleted.");
        await AssertProblemAsync(prefs, HttpStatusCode.Forbidden, "Forbidden", "This account has been deleted.");
        await AssertProblemAsync(delete, HttpStatusCode.Forbidden, "Forbidden", "This account has been deleted.");

        var row = await ReloadAsync(me.Id);
        Assert.Equal("Test person", row.DisplayName);
        Assert.Equal(me.Subject, row.ExternalUserId);
        Assert.Equal(deletedAt, row.DeletedAt);
        Assert.True(row.NotifyPossibleMatches);
    }
}
