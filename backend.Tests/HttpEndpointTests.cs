using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Reunio.Api.Data;
using Reunio.Api.Data.Seeding;
using Reunio.Api.DTOs.AI;
using Reunio.Api.DTOs.Organizations;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.Tests;

/// <summary>
/// Real HTTP requests against the real controllers (see <see cref="TestApiHost"/> for what is, and is not, the same as
/// Program.cs). These are the only tests that prove status codes, headers and JSON; everything else calls services
/// directly. Every user a request creates and every seeded organization is removed afterwards.
/// </summary>
public sealed class HttpEndpointTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private const double BucharestLat = 44.4268, BucharestLon = 26.1025;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), "reunio-http-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _subject = "http-test-" + Guid.NewGuid().ToString("N");
    private TestApiHost _host = null!;

    private HttpClient Client => _host.Client;

    public async Task InitializeAsync()
    {
        await using (var db = database.NewContext())
        {
            await DevelopmentDataSeeder.SeedOrganizationsAsync(db, CancellationToken.None);
        }

        _host = await TestApiHost.StartAsync(database.ConnectionString, _sandbox);
    }

    public async Task DisposeAsync()
    {
        await _host.DisposeAsync();

        await using (var db = database.NewContext())
        {
            await db.Users.Where(user => user.ExternalUserId == _subject).ExecuteDeleteAsync();
            var seeded = OrganizationSeedData.Create().Select(organization => organization.Id).ToList();
            await db.Organizations.Where(organization => seeded.Contains(organization.Id)).ExecuteDeleteAsync();
        }

        if (Directory.Exists(_sandbox))
        {
            Directory.Delete(_sandbox, recursive: true);
        }
    }

    // ---------- Helpers ----------

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private HttpRequestMessage Get(string url, string? subject = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (subject is not null)
        {
            request.Headers.Add(TestApiHost.SubjectHeader, subject);
        }

        return request;
    }

    private HttpRequestMessage Analyze(
        Dictionary<string, string> form, int photos = 1, string? subject = null, bool noSubject = false)
    {
        var content = new MultipartFormDataContent();
        foreach (var (key, value) in form)
        {
            content.Add(new StringContent(value), key);
        }

        for (var index = 0; index < photos; index++)
        {
            var file = new ByteArrayContent(TestFiles.Jpeg(index + 1));
            file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            content.Add(file, "photos", $"photo{index}.jpg");
        }

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/posts/analyze") { Content = content };
        if (subject is not null)
        {
            request.Headers.Add(TestApiHost.SubjectHeader, subject);
        }

        if (noSubject)
        {
            request.Headers.Add(TestApiHost.NoSubjectHeader, "1");
        }

        return request;
    }

    private static Dictionary<string, string> FoundForm(double latitude = BucharestLat, double longitude = BucharestLon) => new()
    {
        ["Type"] = "Found",
        ["Species"] = "Dog",
        ["Breed"] = "Labrador",
        ["Description"] = "Found near the park",
        ["Latitude"] = Number(latitude),
        ["Longitude"] = Number(longitude),
        ["LocationDescription"] = "Central Park",
        ["IncidentAt"] = DateTimeOffset.UtcNow.AddHours(-3).ToString("O", CultureInfo.InvariantCulture),
    };

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(), Json)!;

    // ---------- POST /api/posts/analyze ----------

    [Fact]
    public async Task Analyze_over_http_returns_the_ticket_and_the_nearby_organizations()
    {
        using var response = await Client.SendAsync(Analyze(FoundForm(), photos: 2, subject: _subject));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var body = await ReadAsync<AnalyzePostResponseDto>(response);
        Assert.False(string.IsNullOrEmpty(body.Ticket));
        Assert.True(body.IsAiAvailable);
        Assert.NotNull(body.Analysis);
        Assert.Contains("Fake AI", body.Analysis.Observations.Single());
        Assert.Empty(body.Matches);
        Assert.Equal(
            [OrganizationSeedData.IdOf(8), OrganizationSeedData.IdOf(3), OrganizationSeedData.IdOf(13), OrganizationSeedData.IdOf(14)],
            body.NearbyOrganizations.Select(organization => organization.Id));
        Assert.Equal(OrganizationType.VeterinaryClinic, body.NearbyOrganizations[0].Type);

        // The wire format the mobile app expects: camelCase names, enums as strings.
        using var raw = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var first = raw.RootElement.GetProperty("nearbyOrganizations")[0];
        Assert.Equal("VeterinaryClinic", first.GetProperty("type").GetString());
        Assert.True(first.GetProperty("distanceKm").GetDouble() > 0);
        Assert.True(raw.RootElement.TryGetProperty("expiresAt", out _));

        // The first request of a new identity created its local user, and both photos were staged.
        await using var db = database.NewContext();
        Assert.Equal(1, await db.Users.CountAsync(user => user.ExternalUserId == _subject));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_sandbox, "blobs"), "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task Analyze_over_http_far_from_every_organization_returns_an_empty_list()
    {
        using var response = await Client.SendAsync(Analyze(FoundForm(45.0, 29.0), subject: _subject));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<AnalyzePostResponseDto>(response);
        Assert.Empty(body.NearbyOrganizations);
        Assert.False(string.IsNullOrEmpty(body.Ticket));
    }

    [Fact]
    public async Task Analyze_over_http_for_a_lost_report_returns_no_organizations()
    {
        var form = FoundForm();
        form["Type"] = "Lost";
        form["AnimalName"] = "Rex";

        using var response = await Client.SendAsync(Analyze(form, subject: _subject));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync<AnalyzePostResponseDto>(response);
        Assert.Empty(body.NearbyOrganizations);
        Assert.Null(body.Analysis);
    }

    [Fact]
    public async Task Analyze_without_credentials_is_401()
    {
        using var response = await Client.SendAsync(Analyze(FoundForm()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Analyze_with_an_identity_that_has_no_subject_is_401_problem_details_from_the_exception_mapping()
    {
        // Authenticated, but CurrentUserService cannot tell who: it throws UnauthorizedException inside the controller.
        using var response = await Client.SendAsync(Analyze(FoundForm(), noSubject: true));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType); // ProblemDetails body, written by ApiExceptionHandler
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(401, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Unauthorized", problem.RootElement.GetProperty("title").GetString());
        Assert.Equal("The access token does not identify a user.", problem.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Analyze_with_a_missing_latitude_is_400_before_the_service_runs()
    {
        var form = FoundForm();
        form.Remove("Latitude");

        using var response = await Client.SendAsync(Analyze(form, subject: _subject));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Latitude", await response.Content.ReadAsStringAsync());
        var blobs = Path.Combine(_sandbox, "blobs");
        Assert.Empty(Directory.Exists(blobs) ? Directory.GetFiles(blobs, "*", SearchOption.AllDirectories) : []); // nothing staged
    }

    [Theory]
    [InlineData("91", "26")]
    [InlineData("-91", "26")]
    [InlineData("44", "181")]
    [InlineData("44", "-181")]
    public async Task Analyze_with_an_out_of_range_location_is_400(string latitude, string longitude)
    {
        var form = FoundForm();
        form["Latitude"] = latitude;
        form["Longitude"] = longitude;

        using var response = await Client.SendAsync(Analyze(form, subject: _subject));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Analyze_without_photos_is_400()
    {
        using var response = await Client.SendAsync(Analyze(FoundForm(), photos: 0, subject: _subject));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- GET /api/organizations ----------

    [Fact]
    public async Task Nearby_organizations_over_http_are_ordered_and_filtered()
    {
        var query = $"?latitude={Number(BucharestLat)}&longitude={Number(BucharestLon)}&radiusKm=50&limit=10";

        using var response = await Client.SendAsync(Get("/api/organizations/nearby" + query, _subject));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var organizations = await ReadAsync<List<OrganizationSummaryDto>>(response);
        Assert.Equal(
            [OrganizationSeedData.IdOf(8), OrganizationSeedData.IdOf(3), OrganizationSeedData.IdOf(13), OrganizationSeedData.IdOf(14)],
            organizations.Select(organization => organization.Id));

        using var clinics = await Client.SendAsync(Get("/api/organizations/nearby" + query + "&type=VeterinaryClinic", _subject));
        Assert.Equal([OrganizationSeedData.IdOf(8)], (await ReadAsync<List<OrganizationSummaryDto>>(clinics)).Select(organization => organization.Id));
    }

    [Fact]
    public async Task Nearby_organizations_over_http_with_nothing_in_range_is_an_empty_array()
    {
        using var response = await Client.SendAsync(Get("/api/organizations/nearby?latitude=45&longitude=29&radiusKm=50", _subject));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("[]", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("latitude=91&longitude=26")]
    [InlineData("latitude=44&longitude=181")]
    [InlineData("latitude=44&longitude=26&radiusKm=0")]
    [InlineData("latitude=44&longitude=26&radiusKm=201")]
    [InlineData("latitude=44&longitude=26&limit=0")]
    [InlineData("latitude=44&longitude=26&limit=51")]
    [InlineData("latitude=44&longitude=26&type=Shelter")]
    public async Task Nearby_organizations_over_http_with_invalid_parameters_is_400(string query)
    {
        using var response = await Client.SendAsync(Get("/api/organizations/nearby?" + query, _subject));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_organization_can_be_fetched_by_id_over_http()
    {
        using var response = await Client.SendAsync(Get($"/api/organizations/{OrganizationSeedData.IdOf(8)}", _subject));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var organization = await ReadAsync<OrganizationSummaryDto>(response);
        Assert.Equal("Vet Urgent 24/7", organization.Name);
        Assert.Equal("Open 24/7", organization.OpeningHours);
        Assert.Null(organization.DistanceKm);
    }

    [Theory]
    [InlineData("deadbeef-0000-4000-8000-000000000000")] // does not exist
    [InlineData("5eed0001-0000-4000-8000-000000000019")] // exists but is inactive
    public async Task A_missing_organization_is_404_problem_details(string id)
    {
        using var response = await Client.SendAsync(Get($"/api/organizations/{id}", _subject));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType); // ProblemDetails body, written by ApiExceptionHandler
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(404, problem.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task The_organization_endpoints_require_a_signed_in_user()
    {
        using var nearby = await Client.SendAsync(Get("/api/organizations/nearby?latitude=44&longitude=26"));
        using var byId = await Client.SendAsync(Get($"/api/organizations/{OrganizationSeedData.IdOf(8)}"));

        Assert.Equal(HttpStatusCode.Unauthorized, nearby.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, byId.StatusCode);
    }

    // ---------- UnauthorizedException -> 401 ----------

    [Fact]
    public async Task An_unauthorized_exception_is_mapped_to_401_problem_details()
    {
        using var response = await Client.GetAsync("/test/unauthorized");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType); // ProblemDetails body, written by ApiExceptionHandler

        var body = await response.Content.ReadAsStringAsync();
        using var problem = JsonDocument.Parse(body);
        Assert.Equal(401, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Unauthorized", problem.RootElement.GetProperty("title").GetString());
        Assert.Equal("The access token does not identify a user.", problem.RootElement.GetProperty("detail").GetString());
        Assert.DoesNotContain("at Reunio", body); // no stack trace
    }

    [Fact]
    public async Task The_401_of_the_exception_mapping_carries_no_www_authenticate_header_today()
    {
        // FINDING, not a requirement: RFC 9110 expects a WWW-Authenticate challenge on every 401, and the JWT bearer
        // middleware sends one ("Bearer") when a token is missing or invalid. ApiExceptionHandler does not add one for
        // an UnauthorizedException (a valid token that names no user). The API's conventions don't require it yet and the
        // authentication architecture is out of scope here; if the handler ever adds 'Bearer error="invalid_token"',
        // update this test.
        using var response = await Client.GetAsync("/test/unauthorized");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(response.Headers.WwwAuthenticate);
    }
}
