using Microsoft.EntityFrameworkCore;
using Reunio.Api.Common;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Organizations;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services;

namespace Reunio.Api.Tests;

/// <summary>
/// OrganizationService on a REAL (temporary LocalDB) database. Every test creates its own organizations around its own
/// point, three degrees of latitude (330 km) away from the other tests', so the tests cannot see each other's rows,
/// and removes them afterwards.
/// </summary>
public sealed class OrganizationServiceTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private const double KmPerDegreeOfLatitude = 6371.0088 * Math.PI / 180; // exactly what GeoMath.HaversineKm uses

    // Latitudes 10, 13, ... 82 (25 spots), then the same ones again 10 degrees further east: valid coordinates for any
    // number of tests.
    private static int s_nextSpot;
    private readonly (double Lat, double Lon) _spot = NextSpot();

    private double Lat => _spot.Lat;
    private double Lon => _spot.Lon;

    private static (double, double) NextSpot()
    {
        var index = Interlocked.Increment(ref s_nextSpot) - 1;
        return (10 + 3.0 * (index % 25), 25.0 + 10.0 * (index / 25));
    }

    private readonly List<Guid> _created = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var db = database.NewContext();
        var ids = _created.ToList();
        await db.Organizations.Where(organization => ids.Contains(organization.Id)).ExecuteDeleteAsync();
    }

    // ---------- Helpers ----------

    /// <summary>A point exactly this many kilometres north of the test's origin (along a meridian).</summary>
    private double North(double km) => Lat + km / KmPerDegreeOfLatitude;

    private async Task<Organization> AddAsync(
        string name, double northKm, OrganizationType type = OrganizationType.NGO, bool isActive = true,
        double? latitude = null, double? longitude = null)
    {
        var organization = new Organization
        {
            Name = name,
            Type = type,
            Address = $"{name} street 1",
            City = "Testville",
            Latitude = latitude ?? North(northKm),
            Longitude = longitude ?? Lon,
            Phone = "+40 700 000 000",
            Email = "private@example.org",
            Website = "https://example.org",
            OpeningHours = "Mon–Fri 09:00–17:00",
            IsActive = isActive,
        };

        await using var db = database.NewContext();
        db.Organizations.Add(organization);
        await db.SaveChangesAsync();
        _created.Add(organization.Id);
        return organization;
    }

    private async Task<IReadOnlyList<OrganizationSummaryDto>> NearbyAsync(
        double radiusKm = 50, int limit = 10, OrganizationType? type = null,
        double? latitude = null, double? longitude = null, CancellationToken cancellationToken = default)
    {
        await using var db = database.NewContext();
        return await new OrganizationService(db).GetNearbyAsync(
            new NearbyOrganizationsQueryDto
            {
                Latitude = latitude ?? Lat,
                Longitude = longitude ?? Lon,
                RadiusKm = radiusKm,
                Limit = limit,
                Type = type,
            },
            cancellationToken);
    }

    // ---------- GetAsync ----------

    [Fact]
    public async Task An_existing_organization_is_returned_as_a_dto_without_a_distance()
    {
        var stored = await AddAsync("Shelter", 0, OrganizationType.VeterinaryClinic);

        await using var db = database.NewContext();
        var found = await new OrganizationService(db).GetAsync(stored.Id, CancellationToken.None);

        Assert.Equal(stored.Id, found.Id);
        Assert.Equal("Shelter", found.Name);
        Assert.Equal(OrganizationType.VeterinaryClinic, found.Type);
        Assert.Equal(stored.Address, found.Address);
        Assert.Equal(stored.Latitude, found.Latitude);
        Assert.Equal(stored.Longitude, found.Longitude);
        Assert.Equal(stored.Phone, found.Phone);
        Assert.Equal(stored.Website, found.Website);
        Assert.Equal(stored.OpeningHours, found.OpeningHours);
        Assert.Null(found.DistanceKm); // no reference point
    }

    [Fact]
    public async Task A_nonexistent_organization_is_not_found()
    {
        await using var db = database.NewContext();

        var exception = await Assert.ThrowsAsync<NotFoundException>(
            () => new OrganizationService(db).GetAsync(Guid.NewGuid(), CancellationToken.None));

        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
    }

    [Fact]
    public async Task An_inactive_organization_is_not_found_either()
    {
        var inactive = await AddAsync("Closed", 0, isActive: false);

        await using var db = database.NewContext();

        await Assert.ThrowsAsync<NotFoundException>(
            () => new OrganizationService(db).GetAsync(inactive.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Getting_an_organization_does_not_track_it()
    {
        var stored = await AddAsync("Shelter", 0);

        await using var db = database.NewContext();
        await new OrganizationService(db).GetAsync(stored.Id, CancellationToken.None);

        Assert.Empty(db.ChangeTracker.Entries());
    }

    // ---------- GetNearbyAsync: radius ----------

    [Fact]
    public async Task Organizations_inside_the_radius_are_returned_and_those_outside_are_not()
    {
        var inside = await AddAsync("Inside", 49.5);
        var outside = await AddAsync("Outside", 50.5);

        var result = await NearbyAsync(radiusKm: 50);

        Assert.Equal([inside.Id], result.Select(organization => organization.Id));
        Assert.DoesNotContain(result, organization => organization.Id == outside.Id);
    }

    [Fact]
    public async Task Organizations_just_inside_the_radius_are_found_and_just_outside_are_not()
    {
        // 50 m on either side of the edge, to the north, east and south: the bounding box pre-filter must not cut them.
        var cos = Math.Cos(Lat * Math.PI / 180);
        var kmPerDegreeOfLongitude = KmPerDegreeOfLatitude * cos;
        var insideNorth = await AddAsync("InsideNorth", 19.95);
        var insideSouth = await AddAsync("InsideSouth", 0, latitude: North(-19.95));
        var insideEast = await AddAsync("InsideEast", 0, longitude: Lon + 19.95 / kmPerDegreeOfLongitude);
        await AddAsync("OutsideNorth", 20.05);
        await AddAsync("OutsideEast", 0, longitude: Lon + 20.05 / kmPerDegreeOfLongitude);

        var result = await NearbyAsync(radiusKm: 20);

        Assert.Equivalent(
            new[] { insideNorth.Id, insideSouth.Id, insideEast.Id }, result.Select(organization => organization.Id));
    }

    [Fact]
    public async Task A_point_in_the_corner_of_the_bounding_box_but_outside_the_circle_is_excluded()
    {
        // 80% of the radius to the north AND to the east: inside the square pre-filter, 113% of the radius away.
        const double radius = 50;
        var cos = Math.Cos(Lat * Math.PI / 180);
        var corner = await AddAsync(
            "Corner", 0, latitude: North(radius * 0.8), longitude: Lon + radius * 0.8 / (KmPerDegreeOfLatitude * cos));
        var straight = await AddAsync("Straight", radius * 0.9);

        var result = await NearbyAsync(radiusKm: radius);

        Assert.Equal([straight.Id], result.Select(organization => organization.Id));
        Assert.DoesNotContain(result, organization => organization.Id == corner.Id);
    }

    [Fact]
    public async Task Organizations_south_east_and_west_of_the_point_are_found_too()
    {
        var south = await AddAsync("South", 0, latitude: North(-10));
        var east = await AddAsync("East", 0, longitude: Lon + 0.05);
        var west = await AddAsync("West", 0, longitude: Lon - 0.05);

        var result = await NearbyAsync(radiusKm: 20);

        Assert.Equivalent(new[] { south.Id, east.Id, west.Id }, result.Select(organization => organization.Id));
    }

    // ---------- GetNearbyAsync: distance and ordering ----------

    [Fact]
    public async Task Results_are_ordered_by_distance_and_carry_the_distance()
    {
        // Inserted in scrambled order on purpose.
        var far = await AddAsync("Far", 30);
        var near = await AddAsync("Near", 2);
        var middle = await AddAsync("Middle", 12.5);

        var result = await NearbyAsync();

        Assert.Equal([near.Id, middle.Id, far.Id], result.Select(organization => organization.Id));
        Assert.Equal(2, result[0].DistanceKm!.Value, precision: 2);
        Assert.Equal(12.5, result[1].DistanceKm!.Value, precision: 2);
        Assert.Equal(30, result[2].DistanceKm!.Value, precision: 2);
    }

    [Fact]
    public async Task The_distance_matches_the_great_circle_distance_in_both_directions()
    {
        var diagonal = await AddAsync("Diagonal", 0, latitude: North(8), longitude: Lon + 0.1);

        var result = Assert.Single(await NearbyAsync());

        var expected = GeoMath.HaversineKm(Lat, Lon, diagonal.Latitude, diagonal.Longitude);
        Assert.Equal(expected, result.DistanceKm!.Value, precision: 2);
    }

    [Fact]
    public async Task Organizations_at_the_same_distance_are_ordered_by_name()
    {
        var charlie = await AddAsync("Charlie", 5);
        var alpha = await AddAsync("Alpha", 5);
        var bravo = await AddAsync("Bravo", 5);

        var result = await NearbyAsync();

        Assert.Equal([alpha.Id, bravo.Id, charlie.Id], result.Select(organization => organization.Id));
    }

    [Fact]
    public async Task The_limit_keeps_the_nearest_organizations()
    {
        var nearest = await AddAsync("N1", 1);
        var second = await AddAsync("N2", 2);
        await AddAsync("N3", 3);
        await AddAsync("N4", 4);

        var result = await NearbyAsync(limit: 2);

        Assert.Equal([nearest.Id, second.Id], result.Select(organization => organization.Id));
    }

    // ---------- GetNearbyAsync: filters ----------

    [Fact]
    public async Task Inactive_organizations_are_never_returned()
    {
        var active = await AddAsync("Open", 10);
        await AddAsync("Closed", 1, isActive: false);

        var result = await NearbyAsync();

        Assert.Equal([active.Id], result.Select(organization => organization.Id));
    }

    [Fact]
    public async Task The_type_filter_returns_only_that_type()
    {
        var ngo = await AddAsync("Rescue", 3, OrganizationType.NGO);
        var clinic = await AddAsync("Clinic", 1, OrganizationType.VeterinaryClinic);

        Assert.Equal([ngo.Id], (await NearbyAsync(type: OrganizationType.NGO)).Select(organization => organization.Id));
        Assert.Equal([clinic.Id], (await NearbyAsync(type: OrganizationType.VeterinaryClinic)).Select(organization => organization.Id));
        Assert.Equal([clinic.Id, ngo.Id], (await NearbyAsync()).Select(organization => organization.Id));
    }

    [Fact]
    public async Task Nearby_results_do_not_leak_the_private_fields_and_are_not_tracked()
    {
        await AddAsync("Shelter", 3);

        await using var db = database.NewContext();
        var result = Assert.Single(await new OrganizationService(db).GetNearbyAsync(
            new NearbyOrganizationsQueryDto { Latitude = Lat, Longitude = Lon }, CancellationToken.None));

        Assert.Equal("Shelter", result.Name);
        Assert.Equal("+40 700 000 000", result.Phone);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.DoesNotContain(
            typeof(OrganizationSummaryDto).GetProperties(),
            property => property.Name is "Email" or "IsActive" or "City");
    }

    // ---------- GetNearbyAsync: empty results ----------

    [Fact]
    public async Task No_organizations_at_all_gives_an_empty_list()
    {
        var result = await NearbyAsync();

        Assert.NotNull(result);
        Assert.Empty(result);
    }

    [Fact]
    public async Task Only_organizations_that_are_too_far_give_an_empty_list()
    {
        await AddAsync("Faraway", 80);

        Assert.Empty(await NearbyAsync(radiusKm: 50));
        Assert.Single(await NearbyAsync(radiusKm: 100)); // it IS there, just not within 50 km
    }

    [Fact]
    public async Task A_type_with_no_organizations_gives_an_empty_list()
    {
        await AddAsync("Rescue", 3, OrganizationType.NGO);

        Assert.Empty(await NearbyAsync(type: OrganizationType.VeterinaryClinic));
    }

    // ---------- Invalid input ----------

    [Theory]
    [InlineData(90.0001, 25, 50, 10)]
    [InlineData(-90.0001, 25, 50, 10)]
    [InlineData(double.NaN, 25, 50, 10)]
    [InlineData(double.PositiveInfinity, 25, 50, 10)]
    [InlineData(45, 180.0001, 50, 10)]
    [InlineData(45, -180.0001, 50, 10)]
    [InlineData(45, double.NaN, 50, 10)]
    [InlineData(45, 25, 0.99, 10)]
    [InlineData(45, 25, 0, 10)]
    [InlineData(45, 25, -5, 10)]
    [InlineData(45, 25, 200.01, 10)]
    [InlineData(45, 25, double.NaN, 10)]
    [InlineData(45, 25, double.PositiveInfinity, 10)]
    [InlineData(45, 25, 50, 0)]
    [InlineData(45, 25, 50, -1)]
    [InlineData(45, 25, 50, 51)]
    public async Task Invalid_coordinates_radius_and_limit_are_bad_requests(
        double latitude, double longitude, double radiusKm, int limit)
    {
        await using var db = database.NewContext();
        var service = new OrganizationService(db);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => service.GetNearbyAsync(
            new NearbyOrganizationsQueryDto { Latitude = latitude, Longitude = longitude, RadiusKm = radiusKm, Limit = limit },
            CancellationToken.None));

        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
    }

    [Fact]
    public async Task An_undefined_organization_type_is_a_bad_request()
    {
        await using var db = database.NewContext();

        await Assert.ThrowsAsync<BadRequestException>(() => new OrganizationService(db).GetNearbyAsync(
            new NearbyOrganizationsQueryDto { Latitude = 45, Longitude = 25, Type = (OrganizationType)99 },
            CancellationToken.None));
    }

    [Fact]
    public async Task Every_problem_is_reported_at_once()
    {
        await using var db = database.NewContext();

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => new OrganizationService(db).GetNearbyAsync(
            new NearbyOrganizationsQueryDto { Latitude = 100, Longitude = 200, RadiusKm = 0, Limit = 0 },
            CancellationToken.None));

        Assert.Contains("latitude", exception.Message);
        Assert.Contains("longitude", exception.Message);
        Assert.Contains("radius", exception.Message);
        Assert.Contains("limit", exception.Message);
    }

    [Fact]
    public async Task The_boundary_values_of_the_ranges_are_valid()
    {
        await AddAsync("Somewhere", 1);

        Assert.Empty(await NearbyAsync(radiusKm: 1, limit: 1, latitude: 90, longitude: 180));
        Assert.Empty(await NearbyAsync(radiusKm: 200, limit: 50, latitude: -90, longitude: -180));
        Assert.Single(await NearbyAsync(radiusKm: 200, limit: 50));
    }

    [Fact]
    public async Task A_missing_query_is_an_argument_error()
    {
        await using var db = database.NewContext();

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => new OrganizationService(db).GetNearbyAsync(null!, CancellationToken.None));
    }

    // ---------- Cancellation ----------

    [Fact]
    public async Task A_cancelled_token_cancels_both_queries()
    {
        var stored = await AddAsync("Shelter", 1);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NearbyAsync(cancellationToken: cancelled.Token));

        await using var db = database.NewContext();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new OrganizationService(db).GetAsync(stored.Id, cancelled.Token));
    }
}
