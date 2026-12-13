using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.DTOs.Map;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.Tests;

/// <summary>
/// TEST-HOST HTTP TESTS (see <see cref="TestApiHost"/>): real Kestrel, the real MapController, JSON options,
/// model validation, exception mapping, the authorization fallback policy and the real MapService on LocalDB.
/// Only the authentication scheme is a test one (header X-Test-Oid), because Entra tokens cannot be issued locally.
/// These are NOT requests against the application started with `dotnet run`.
/// </summary>
public sealed class MapHttpTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "reunio-map-http-" + Guid.NewGuid().ToString("N"));
    private TestApiHost _host = null!;

    private HttpClient Client => _host.Client;

    public async Task InitializeAsync()
    {
        await using (var db = database.NewContext())
        {
            await db.Posts.ExecuteDeleteAsync();
            await db.Users.ExecuteDeleteAsync();
            await db.Organizations.ExecuteDeleteAsync();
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
        using var response = await Send(HttpMethod.Get, Box(), subject);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var db = database.NewContext();
        var id = await db.Users.Where(user => user.ExternalUserId == subject).Select(user => user.Id).SingleAsync();
        return new Person(subject, id);
    }

    private static string Box(
        double minLat = 44, double maxLat = 45, double minLon = 26, double maxLon = 27, string? extra = null) =>
        "/api/map?minLatitude=" + minLat + "&maxLatitude=" + maxLat + "&minLongitude=" + minLon + "&maxLongitude=" + maxLon
        + (extra is null ? "" : "&" + extra);

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, string? subject)
    {
        var request = new HttpRequestMessage(method, url);
        if (subject is not null)
        {
            request.Headers.Add(TestApiHost.SubjectHeader, subject);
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
            Breed = "Labrador",
            Description = "Friendly, red collar",
            Latitude = 44.5,
            Longitude = 26.5,
            LocationDescription = "Parcul Tineretului",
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

    private async Task<Organization> SeedOrganizationAsync(
        string name, OrganizationType type = OrganizationType.NGO, bool isActive = true, double latitude = 44.4)
    {
        var organization = new Organization
        {
            Name = name,
            Type = type,
            Address = name + " street 1",
            City = "Hidden City",
            Latitude = latitude,
            Longitude = 26.4,
            Phone = "+40 721 000 000",
            Email = "private-org@example.test",
            Website = "https://example.org/" + name,
            OpeningHours = "Open 24/7",
            IsActive = isActive,
        };

        await using var db = database.NewContext();
        db.Organizations.Add(organization);
        await db.SaveChangesAsync();
        return organization;
    }

    // ---------- Authentication and routes ----------

    [Fact]
    public async Task The_map_requires_authentication()
    {
        using var response = await Send(HttpMethod.Get, Box(), subject: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_token_without_a_subject_cannot_load_the_map()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Box());
        request.Headers.Add(TestApiHost.NoSubjectHeader, "1");

        using var response = await Client.SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "Unauthorized");
    }

    [Theory]
    [InlineData("POST", "/api/map")]
    [InlineData("PUT", "/api/map")]
    [InlineData("PATCH", "/api/map")]
    [InlineData("DELETE", "/api/map")]
    public async Task A_different_method_on_the_map_is_not_allowed(string method, string url)
    {
        var me = await SignInAsync("me");

        using var response = await Send(new HttpMethod(method), url, me.Subject);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/map/markers")]
    [InlineData("GET", "/api/map/posts")]
    [InlineData("GET", "/api/maps")]
    [InlineData("POST", "/api/map/markers")]
    public async Task Paths_outside_the_contract_are_not_found(string method, string url)
    {
        var me = await SignInAsync("me");

        using var response = await Send(new HttpMethod(method), url, me.Subject);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- JSON ----------

    [Fact]
    public async Task The_map_is_json_with_camel_case_names_and_enums_as_strings()
    {
        var author = await SignInAsync("author");
        var viewer = await SignInAsync("viewer");
        var post = await SeedPostAsync(author, stored =>
        {
            stored.CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        });
        var older = await SeedPostAsync(author, stored =>
        {
            stored.Type = PostType.Found;
            stored.AnimalName = null;
            stored.Species = AnimalSpecies.Cat;
            stored.CreatedAt = DateTimeOffset.UtcNow.AddHours(-5);
        });
        var clinic = await SeedOrganizationAsync("Clinic", OrganizationType.VeterinaryClinic, latitude: 44.2);
        var ngo = await SeedOrganizationAsync("Rescue", OrganizationType.NGO, latitude: 44.3);
        await SeedOrganizationAsync("Closed", isActive: false);
        await SeedPostAsync(author, stored =>
        {
            stored.Status = PostStatus.Resolved;
            stored.ResolvedAt = DateTimeOffset.UtcNow;
            stored.CreatedAt = DateTimeOffset.UtcNow;
        });

        await using (var db = database.NewContext())
        {
            db.SavedPosts.Add(new SavedPost { UserId = viewer.Id, PostId = post.Id, SavedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        using var response = await Send(HttpMethod.Get, Box(), viewer.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var body = await ReadAsync<MapResponseDto>(response);
        Assert.Equal([post.Id, older.Id], body.Posts.Select(item => item.Id));
        Assert.Equal([clinic.Id, ngo.Id], body.Organizations.Select(item => item.Id));
        Assert.True(body.Posts[0].IsSaved);
        Assert.False(body.Posts[1].IsSaved);
        Assert.Null(body.Organizations[0].DistanceKm);
        Assert.Equal("Open 24/7", body.Organizations[0].OpeningHours);

        using var raw = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var firstPost = raw.RootElement.GetProperty("posts")[0];
        Assert.Equal("Lost", firstPost.GetProperty("type").GetString());
        Assert.Equal("Active", firstPost.GetProperty("status").GetString());
        Assert.Equal("Dog", firstPost.GetProperty("species").GetString());
        Assert.Equal("VeterinaryClinic", raw.RootElement.GetProperty("organizations")[0].GetProperty("type").GetString());
        Assert.False(raw.RootElement.TryGetProperty("Posts", out _));
    }

    [Fact]
    public async Task Filters_come_from_the_query_string()
    {
        var author = await SignInAsync("author");
        var viewer = await SignInAsync("viewer");
        var match = await SeedPostAsync(author, stored =>
        {
            stored.Species = AnimalSpecies.Cat;
            stored.IncidentAt = DateTimeOffset.UtcNow.AddDays(-2);
        });
        await SeedPostAsync(author, stored => stored.Species = AnimalSpecies.Dog);
        var clinic = await SeedOrganizationAsync("Clinic", OrganizationType.VeterinaryClinic);
        await SeedOrganizationAsync("Rescue", OrganizationType.NGO);

        using var response = await Send(
            HttpMethod.Get,
            Box(extra: "includeFound=false&includeNgos=false&species=Cat&period=Last7Days"),
            viewer.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<MapResponseDto>(response);
        Assert.Equal([match.Id], body.Posts.Select(item => item.Id));
        Assert.Equal([clinic.Id], body.Organizations.Select(item => item.Id));
    }

    [Fact]
    public async Task An_empty_viewport_is_two_empty_arrays()
    {
        var viewer = await SignInAsync("viewer");
        await SeedPostAsync(await SignInAsync("author"), stored => stored.Latitude = 10);
        await SeedOrganizationAsync("Far away", latitude: 10);

        using var response = await Send(HttpMethod.Get, Box(), viewer.Subject);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("{\"posts\":[],\"organizations\":[]}", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_response_hides_private_fields_and_returns_the_exact_coordinates()
    {
        var author = await SignInAsync("author");
        var viewer = await SignInAsync("viewer");
        await using (var db = database.NewContext())
        {
            var user = await db.Users.SingleAsync(candidate => candidate.Id == author.Id);
            user.Email = "secret-user@example.test";
            await db.SaveChangesAsync();
        }

        var post = await SeedPostAsync(author, stored =>
        {
            stored.IsLocationApproximate = true;
            stored.Latitude = 44.426812345;
            stored.Longitude = 26.102512345;
            stored.IdentifyingDetails = "MICROCHIP-SECRET";
            stored.Description = "Friendly";
        });
        await SeedOrganizationAsync("Shelter");
        await using (var db = database.NewContext())
        {
            db.Comments.Add(new Comment
            {
                PostId = post.Id,
                AuthorId = viewer.Id,
                Text = "comment-secret-text",
            });
            await db.SaveChangesAsync();
        }

        using var viewerResponse = await Send(HttpMethod.Get, Box(), viewer.Subject);
        var viewerJson = await viewerResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, viewerResponse.StatusCode);
        Assert.DoesNotContain("secret-user@example.test", viewerJson);
        Assert.DoesNotContain("private-org@example.test", viewerJson);
        Assert.DoesNotContain("Hidden City", viewerJson);
        Assert.DoesNotContain("MICROCHIP-SECRET", viewerJson);
        Assert.DoesNotContain("comment-secret-text", viewerJson);
        Assert.DoesNotContain("externalUserId", viewerJson, StringComparison.OrdinalIgnoreCase);

        var seen = JsonSerializer.Deserialize<MapResponseDto>(viewerJson, Json)!.Posts.Single();
        Assert.Equal(44.426812345, seen.Latitude);
        Assert.Equal(26.102512345, seen.Longitude);
        Assert.True(seen.IsLocationApproximate);
        Assert.Equal("Friendly", seen.ShortDescription);

        using var raw = JsonDocument.Parse(viewerJson);
        var authorJson = raw.RootElement.GetProperty("posts")[0].GetProperty("author");
        Assert.False(authorJson.TryGetProperty("email", out _));
        Assert.Equal("Test person", authorJson.GetProperty("displayName").GetString());
        var organization = raw.RootElement.GetProperty("organizations")[0];
        Assert.False(organization.TryGetProperty("email", out _));
        Assert.False(organization.TryGetProperty("city", out _));
        Assert.Equal(JsonValueKind.Null, organization.GetProperty("distanceKm").ValueKind);

        using var authorResponse = await Send(HttpMethod.Get, Box(), author.Subject);
        var seenByAuthor = (await ReadAsync<MapResponseDto>(authorResponse)).Posts.Single();
        Assert.Equal(seen.Latitude, seenByAuthor.Latitude);
        Assert.Equal(seen.Longitude, seenByAuthor.Longitude);

        using var tight = await Send(HttpMethod.Get, Viewport(44.426612345, 44.427012345, 26.102312345, 26.102712345), viewer.Subject);
        Assert.Equal(post.Id, Assert.Single((await ReadAsync<MapResponseDto>(tight)).Posts).Id);

        // Old 0.005-degree cell centre (44.4275, 26.1025). It does not contain the stored latitude.
        using var oldCell = await Send(HttpMethod.Get, Viewport(44.42735, 44.42765, 26.1015, 26.1035), viewer.Subject);
        Assert.Empty((await ReadAsync<MapResponseDto>(oldCell)).Posts);
    }

    private static string Viewport(double minLat, double maxLat, double minLon, double maxLon) =>
        string.Create(CultureInfo.InvariantCulture,
            $"/api/map?minLatitude={minLat}&maxLatitude={maxLat}&minLongitude={minLon}&maxLongitude={maxLon}");

    // ---------- Validation ----------

    [Theory]
    [InlineData("/api/map")]
    [InlineData("/api/map?minLatitude=44&maxLatitude=44&minLongitude=26&maxLongitude=27")]
    [InlineData("/api/map?minLatitude=44&maxLatitude=45&minLongitude=27&maxLongitude=26")]
    [InlineData("/api/map?minLatitude=91&maxLatitude=92&minLongitude=26&maxLongitude=27")]
    [InlineData("/api/map?minLatitude=44&maxLatitude=45&minLongitude=26&maxLongitude=181")]
    [InlineData("/api/map?minLatitude=44&maxLatitude=45&minLongitude=26&maxLongitude=27&species=Dragon")]
    [InlineData("/api/map?minLatitude=44&maxLatitude=45&minLongitude=26&maxLongitude=27&species=99")]
    [InlineData("/api/map?minLatitude=44&maxLatitude=45&minLongitude=26&maxLongitude=27&period=Yesterday")]
    [InlineData("/api/map?minLatitude=44&maxLatitude=45&minLongitude=26&maxLongitude=27&includeLost=maybe")]
    public async Task A_bad_map_query_is_a_400(string url)
    {
        var viewer = await SignInAsync("viewer");

        using var response = await Send(HttpMethod.Get, url, viewer.Subject);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_inverted_box_names_the_bound_in_the_validation_problem()
    {
        var viewer = await SignInAsync("viewer");

        using var response = await Send(
            HttpMethod.Get,
            "/api/map?minLatitude=45&maxLatitude=44&minLongitude=26&maxLongitude=27",
            viewer.Subject);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("MinLatitude", await response.Content.ReadAsStringAsync());
    }
}
