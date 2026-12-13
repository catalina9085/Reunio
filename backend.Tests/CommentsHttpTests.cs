using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.DTOs.Comments;
using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.Tests;

/// <summary>
/// TEST-HOST HTTP TESTS (see <see cref="TestApiHost"/>): real Kestrel, the real CommentsController, JSON options,
/// model validation, exception mapping, the authorization fallback policy and the real CommentService on LocalDB.
/// Only the authentication scheme is a test one (header X-Test-Oid), because Entra tokens cannot be issued locally.
/// These are NOT requests against the application started with `dotnet run`.
/// </summary>
public sealed class CommentsHttpTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "reunio-comments-http-" + Guid.NewGuid().ToString("N"));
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

    private Task<HttpResponseMessage> SendRaw(string url, string? subject, string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (subject is not null)
        {
            request.Headers.Add(TestApiHost.SubjectHeader, subject);
        }

        return Client.SendAsync(request);
    }

    private async Task<Post> SeedPostAsync(Person author, Action<Post>? configure = null)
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
            CreatedAt = DateTimeOffset.UtcNow.AddHours(-1),
            UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1),
        };
        configure?.Invoke(post);

        await using var db = database.NewContext();
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post;
    }

    private async Task<Comment> SeedCommentAsync(Post post, Person author, string text, int minutesAgo)
    {
        var comment = new Comment
        {
            PostId = post.Id,
            AuthorId = author.Id,
            Text = text,
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo),
        };

        await using var db = database.NewContext();
        db.Comments.Add(comment);
        await db.SaveChangesAsync();
        return comment;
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

    private async Task<int> CountAsync(Guid postId)
    {
        await using var db = database.NewContext();
        return await db.Comments.AsNoTracking().CountAsync(comment => comment.PostId == postId);
    }

    private static string Url(Guid postId, string query = "") => $"/api/posts/{postId}/comments{query}";

    // ---------- Authentication ----------

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task Both_comment_endpoints_require_authentication(string method)
    {
        using var response = await Send(new HttpMethod(method), Url(Guid.NewGuid()), subject: null,
            body: method == "POST" ? new { text = "Hello" } : null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_token_without_a_subject_cannot_comment()
    {
        var author = await SignInAsync("author");
        var post = await SeedPostAsync(author);
        var request = new HttpRequestMessage(HttpMethod.Post, Url(post.Id))
        {
            Content = JsonContent.Create(new { text = "Hello" }, options: Json),
        };
        request.Headers.Add(TestApiHost.NoSubjectHeader, "1");

        using var response = await Client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Unauthorized");
        Assert.Equal(0, await CountAsync(post.Id));
    }

    // ---------- Listing ----------

    [Fact]
    public async Task Comments_are_json_with_camel_case_names_oldest_first()
    {
        var author = await SignInAsync("author");
        var viewer = await SignInAsync("viewer");
        var post = await SeedPostAsync(author);
        var newer = await SeedCommentAsync(post, viewer, "Second", minutesAgo: 1);
        var older = await SeedCommentAsync(post, author, "First", minutesAgo: 5);

        using var response = await Send(HttpMethod.Get, Url(post.Id), viewer.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var raw = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var items = raw.RootElement.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal(older.Id, items[0].GetProperty("id").GetGuid());
        Assert.Equal(newer.Id, items[1].GetProperty("id").GetGuid());
        Assert.Equal(post.Id, items[0].GetProperty("postId").GetGuid());
        Assert.Equal("First", items[0].GetProperty("text").GetString());
        Assert.Equal(author.Id, items[0].GetProperty("author").GetProperty("id").GetGuid());
        Assert.False(items[0].GetProperty("author").GetProperty("isDeleted").GetBoolean());
        Assert.True(items[0].TryGetProperty("createdAt", out _));
        Assert.False(items[0].GetProperty("author").TryGetProperty("email", out _)); // nothing private
        Assert.Equal(JsonValueKind.Null, raw.RootElement.GetProperty("nextCursor").ValueKind);
    }

    [Fact]
    public async Task A_post_without_comments_is_an_empty_list()
    {
        var author = await SignInAsync("author");
        var post = await SeedPostAsync(author);

        using var response = await Send(HttpMethod.Get, Url(post.Id), author.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ReadAsync<CursorPageDto<CommentDto>>(response);
        Assert.Empty(page.Items);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task Comments_page_over_http_with_the_returned_cursor()
    {
        var author = await SignInAsync("author");
        var viewer = await SignInAsync("viewer");
        var post = await SeedPostAsync(author);
        var comments = new List<Comment>();
        for (var minutes = 5; minutes >= 1; minutes--)
        {
            comments.Add(await SeedCommentAsync(post, viewer, $"c{minutes}", minutes));
        }

        var seen = new List<Guid>();
        string? cursor = null;
        var requests = 0;
        do
        {
            var query = "?limit=2" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
            using var response = await Send(HttpMethod.Get, Url(post.Id, query), viewer.Subject);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var page = await ReadAsync<CursorPageDto<CommentDto>>(response);
            seen.AddRange(page.Items.Select(item => item.Id));
            cursor = page.NextCursor;
            requests++;
        }
        while (cursor is not null && requests < 10);

        Assert.Equal(3, requests);
        Assert.Equal(comments.Select(comment => comment.Id), seen);
    }

    [Fact]
    public async Task The_comments_of_a_missing_post_are_a_404_problem_and_a_malformed_id_does_not_match_a_route()
    {
        var viewer = await SignInAsync("viewer");

        using var missing = await Send(HttpMethod.Get, Url(Guid.NewGuid()), viewer.Subject);
        using var malformed = await Send(HttpMethod.Get, "/api/posts/not-a-guid/comments", viewer.Subject);

        await AssertProblemAsync(missing, HttpStatusCode.NotFound, "Not found");
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
    }

    [Theory]
    [InlineData("cursor=garbage")]
    [InlineData("cursor=AAAA")]
    [InlineData("limit=0")]
    [InlineData("limit=51")]
    [InlineData("limit=abc")]
    public async Task A_bad_paging_query_is_a_400(string query)
    {
        var author = await SignInAsync("author");
        var post = await SeedPostAsync(author);

        using var response = await Send(HttpMethod.Get, Url(post.Id, "?" + query), author.Subject);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_syntactically_valid_but_unissued_cursor_is_a_400_problem_from_the_service()
    {
        var author = await SignInAsync("author");
        var post = await SeedPostAsync(author);

        using var response = await Send(HttpMethod.Get, Url(post.Id, "?cursor=AAAA"), author.Subject);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "Bad request");
    }

    // ---------- Adding ----------

    [Fact]
    public async Task Adding_a_comment_returns_the_dto_with_the_signed_in_user_as_author()
    {
        var owner = await SignInAsync("owner");
        var me = await SignInAsync("me");
        var post = await SeedPostAsync(owner);

        using var response = await Send(HttpMethod.Post, Url(post.Id), me.Subject, new { text = "  I saw him!  " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var comment = await ReadAsync<CommentDto>(response);
        Assert.Equal("I saw him!", comment.Text);
        Assert.Equal(post.Id, comment.PostId);
        Assert.Equal(me.Id, comment.Author.Id);
        Assert.Equal("Test person", comment.Author.DisplayName);
        Assert.True(Math.Abs((DateTimeOffset.UtcNow - comment.CreatedAt).TotalMinutes) < 2);
        Assert.Equal(1, await CountAsync(post.Id));
    }

    [Fact]
    public async Task A_user_id_in_the_body_is_ignored()
    {
        var owner = await SignInAsync("owner");
        var me = await SignInAsync("me");
        var post = await SeedPostAsync(owner);

        using var response = await Send(HttpMethod.Post, Url(post.Id), me.Subject, new
        {
            text = "Hello",
            userId = owner.Id,
            authorId = owner.Id,
            author = new { id = owner.Id },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var comment = await ReadAsync<CommentDto>(response);
        Assert.Equal(me.Id, comment.Author.Id);
        await using var db = database.NewContext();
        Assert.Equal(me.Id, (await db.Comments.AsNoTracking().SingleAsync()).AuthorId);
    }

    [Fact]
    public async Task A_new_comment_is_listed_and_counted_in_the_post_details()
    {
        var owner = await SignInAsync("owner");
        var me = await SignInAsync("me");
        var post = await SeedPostAsync(owner);

        using var added = await Send(HttpMethod.Post, Url(post.Id), me.Subject, new { text = "Hello" });
        using var list = await Send(HttpMethod.Get, Url(post.Id), owner.Subject);
        using var details = await Send(HttpMethod.Get, $"/api/posts/{post.Id}", owner.Subject);

        var created = await ReadAsync<CommentDto>(added);
        var page = await ReadAsync<CursorPageDto<CommentDto>>(list);
        Assert.Equal([created.Id], page.Items.Select(item => item.Id));
        Assert.Equal(1, (await ReadAsync<PostDetailsDto>(details)).CommentCount);
    }

    [Fact]
    public async Task A_resolved_post_accepts_comments_over_http()
    {
        var owner = await SignInAsync("owner");
        var me = await SignInAsync("me");
        var post = await SeedPostAsync(owner, p => { p.Status = PostStatus.Resolved; p.ResolvedAt = DateTimeOffset.UtcNow; });

        using var response = await Send(HttpMethod.Post, Url(post.Id), me.Subject, new { text = "Great news" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, await CountAsync(post.Id));
    }

    [Fact]
    public async Task Adding_a_comment_to_a_missing_post_is_a_404_problem()
    {
        var me = await SignInAsync("me");

        using var response = await Send(HttpMethod.Post, Url(Guid.NewGuid()), me.Subject, new { text = "Hello" });

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "Not found");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"text\":null}")]
    [InlineData("{\"text\":\"\"}")]
    [InlineData("{\"text\":\"   \"}")]
    [InlineData("not json")]
    public async Task A_missing_blank_or_malformed_body_is_a_400_and_stores_nothing(string json)
    {
        var owner = await SignInAsync("owner");
        var post = await SeedPostAsync(owner);

        using var response = await SendRaw(Url(post.Id), owner.Subject, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountAsync(post.Id));
    }

    [Fact]
    public async Task A_request_without_a_body_is_a_client_error()
    {
        var owner = await SignInAsync("owner");
        var post = await SeedPostAsync(owner);

        using var response = await Send(HttpMethod.Post, Url(post.Id), owner.Subject);

        Assert.True((int)response.StatusCode is >= 400 and < 500);
        Assert.Equal(0, await CountAsync(post.Id));
    }

    [Fact]
    public async Task The_maximum_length_is_accepted_and_one_character_more_is_a_400()
    {
        var owner = await SignInAsync("owner");
        var post = await SeedPostAsync(owner);

        using var ok = await Send(HttpMethod.Post, Url(post.Id), owner.Subject, new { text = new string('a', 500) });
        using var tooLong = await Send(HttpMethod.Post, Url(post.Id), owner.Subject, new { text = new string('a', 501) });

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(1, await CountAsync(post.Id));
    }

    [Fact]
    public async Task A_comment_cannot_be_edited_or_deleted_because_the_contract_has_no_such_endpoint()
    {
        var owner = await SignInAsync("owner");
        var post = await SeedPostAsync(owner);
        var comment = await SeedCommentAsync(post, owner, "Mine", minutesAgo: 1);

        using var delete = await Send(HttpMethod.Delete, Url(post.Id) + "/" + comment.Id, owner.Subject);
        using var put = await Send(HttpMethod.Put, Url(post.Id) + "/" + comment.Id, owner.Subject, new { text = "x" });
        using var deleteCollection = await Send(HttpMethod.Delete, Url(post.Id), owner.Subject);

        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, deleteCollection.StatusCode);
        Assert.Equal(1, await CountAsync(post.Id));
    }
}
