using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Reunio.Api.Data;
using Reunio.Api.Data.Seeding;
using Reunio.Api.DTOs.Organizations;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services;

namespace Reunio.Api.Tests;

/// <summary>
/// The development sample organizations, on a REAL (temporary LocalDB) database. Each test starts from an empty
/// Organizations table and leaves it empty.
/// </summary>
public sealed class OrganizationSeedTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    // Reference points: central Bucharest, and the middle of the Danube Delta (nothing within 90 km).
    private const double BucharestLat = 44.4268, BucharestLon = 26.1025;
    private const double DeltaLat = 45.0, DeltaLon = 29.0;

    public Task InitializeAsync() => ClearAsync();

    public Task DisposeAsync() => ClearAsync();

    private async Task ClearAsync()
    {
        await using var db = database.NewContext();
        await db.Organizations.ExecuteDeleteAsync();
    }

    private async Task<int> CountAsync()
    {
        await using var db = database.NewContext();
        return await db.Organizations.CountAsync();
    }

    private async Task<int> SeedAsync()
    {
        await using var db = database.NewContext();
        return await DevelopmentDataSeeder.SeedOrganizationsAsync(db, CancellationToken.None);
    }

    private async Task<IReadOnlyList<OrganizationSummaryDto>> NearbyAsync(
        double latitude, double longitude, double radiusKm = 50, int limit = 50, OrganizationType? type = null)
    {
        await using var db = database.NewContext();
        return await new OrganizationService(db).GetNearbyAsync(
            new NearbyOrganizationsQueryDto
            {
                Latitude = latitude, Longitude = longitude, RadiusKm = radiusKm, Limit = limit, Type = type,
            },
            CancellationToken.None);
    }

    private static IEnumerable<Guid> Ids(IEnumerable<OrganizationSummaryDto> organizations) =>
        organizations.Select(organization => organization.Id);

    // ---------- The data itself ----------

    [Fact]
    public void The_seed_data_is_valid_and_has_unique_deterministic_ids()
    {
        var first = OrganizationSeedData.Create();
        var second = OrganizationSeedData.Create();

        Assert.True(first.Count >= 15);
        Assert.Equal(first.Count, first.Select(organization => organization.Id).Distinct().Count());
        Assert.Equal(first.Select(organization => organization.Id), second.Select(organization => organization.Id));
        Assert.Equal(new Guid("5eed0001-0000-4000-8000-000000000001"), OrganizationSeedData.IdOf(1));
        Assert.NotSame(first[0], second[0]); // a fresh copy each time

        Assert.All(first, organization =>
        {
            Assert.False(string.IsNullOrWhiteSpace(organization.Name));
            Assert.False(string.IsNullOrWhiteSpace(organization.Address));
            Assert.True(Enum.IsDefined(organization.Type));
            // Romania.
            Assert.InRange(organization.Latitude, 43.5, 48.3);
            Assert.InRange(organization.Longitude, 20.2, 29.8);
            // Fictional contact data only.
            Assert.EndsWith("@example.org", organization.Email);
            Assert.StartsWith("+40 700 000 ", organization.Phone);
            Assert.True(organization.Website is null || organization.Website.StartsWith("https://example.org/"));
        });
    }

    [Fact]
    public void The_seed_data_covers_both_types_and_one_inactive_organization()
    {
        var all = OrganizationSeedData.Create();

        Assert.Contains(all, organization => organization.Type == OrganizationType.NGO);
        Assert.Contains(all, organization => organization.Type == OrganizationType.VeterinaryClinic);
        var inactive = Assert.Single(all, organization => !organization.IsActive);
        Assert.Equal(OrganizationSeedData.InactiveClinicId, inactive.Id);
    }

    // ---------- Idempotency ----------

    [Fact]
    public async Task Seeding_an_empty_database_inserts_everything()
    {
        var inserted = await SeedAsync();

        Assert.Equal(OrganizationSeedData.Create().Count, inserted);
        Assert.Equal(inserted, await CountAsync());
    }

    [Fact]
    public async Task Seeding_twice_adds_nothing_the_second_time()
    {
        var first = await SeedAsync();
        var second = await SeedAsync();
        var third = await SeedAsync();

        Assert.True(first > 0);
        Assert.Equal(0, second);
        Assert.Equal(0, third);
        Assert.Equal(first, await CountAsync());
    }

    [Fact]
    public async Task Seeding_adds_only_the_rows_that_are_missing_and_never_overwrites_edits()
    {
        await SeedAsync();
        var total = await CountAsync();

        await using (var db = database.NewContext())
        {
            await db.Organizations.Where(organization => organization.Id == OrganizationSeedData.IdOf(3)).ExecuteDeleteAsync();
            await db.Organizations
                .Where(organization => organization.Id == OrganizationSeedData.IdOf(1))
                .ExecuteUpdateAsync(set => set.SetProperty(organization => organization.Name, "Edited by hand"));
        }

        var inserted = await SeedAsync();

        Assert.Equal(1, inserted);
        Assert.Equal(total, await CountAsync());
        await using var check = database.NewContext();
        Assert.Equal("Edited by hand", (await check.Organizations.FindAsync(OrganizationSeedData.IdOf(1)))!.Name);
        Assert.NotNull(await check.Organizations.FindAsync(OrganizationSeedData.IdOf(3)));
    }

    [Fact]
    public async Task Seeding_leaves_other_organizations_alone()
    {
        await using (var db = database.NewContext())
        {
            db.Organizations.Add(new Organization { Name = "Mine", Address = "Somewhere 1", Type = OrganizationType.NGO });
            await db.SaveChangesAsync();
        }

        var inserted = await SeedAsync();

        Assert.Equal(inserted + 1, await CountAsync());
    }

    [Fact]
    public async Task Two_seeders_running_at_the_same_time_do_not_duplicate_or_fail()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SeedAsync()));

        Assert.Equal(OrganizationSeedData.Create().Count, await CountAsync());
        Assert.Equal(OrganizationSeedData.Create().Count, results.Sum()); // each row was inserted by exactly one of them
    }

    // ---------- When it runs ----------

    private ServiceProvider Services(string connectionString) =>
        new ServiceCollection()
            .AddDbContext<ReunioDbContext>(options => options.UseSqlServer(connectionString))
            .BuildServiceProvider();

    [Fact]
    public async Task The_startup_seeding_inserts_in_development()
    {
        await using var services = Services(database.ConnectionString);

        var inserted = await DevelopmentDataSeeder.SeedAsync(
            services, new TestEnvironment(Environments.Development, Path.GetTempPath()), NullLogger.Instance);

        Assert.Equal(OrganizationSeedData.Create().Count, inserted);
        Assert.Equal(inserted, await CountAsync());
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    [InlineData("")]
    public async Task The_startup_seeding_does_nothing_outside_development(string environment)
    {
        await using var services = Services(database.ConnectionString);

        var inserted = await DevelopmentDataSeeder.SeedAsync(
            services, new TestEnvironment(environment, Path.GetTempPath()), NullLogger.Instance);

        Assert.Equal(0, inserted);
        Assert.Equal(0, await CountAsync());
    }

    [Theory]
    [InlineData("Server=(localdb)\\MSSQLLocalDB;Database=Reunio;Trusted_Connection=True")]
    [InlineData("Server=(LocalDB)\\MSSQLLocalDB;Database=Reunio")]
    [InlineData("Data Source=.;Initial Catalog=Reunio")]
    [InlineData("Data Source=.\\SQLEXPRESS;Initial Catalog=Reunio")]
    [InlineData("Server=localhost,1433;Database=Reunio")]
    [InlineData("Server=tcp:LOCALHOST\\SQLEXPRESS,1433;Database=Reunio")]
    [InlineData("Server=127.0.0.1;Database=Reunio")]
    [InlineData("Server=(local);Database=Reunio")]
    public void Local_servers_are_recognized_as_local(string connectionString) =>
        Assert.True(DevelopmentDataSeeder.IsLocalDatabase(connectionString));

    [Fact]
    public void This_computer_is_local_too() =>
        Assert.True(DevelopmentDataSeeder.IsLocalDatabase($"Server={Environment.MachineName};Database=Reunio"));

    [Theory]
    [InlineData("Server=tcp:sql-reunio-dev.database.windows.net,1433;Database=ReunioDb;User ID=x;Password=y")]
    [InlineData("Server=sql-reunio-dev.database.windows.net;Database=ReunioDb")]
    [InlineData("Server=10.0.0.5;Database=Reunio")]
    [InlineData("Server=localhost.evil.example;Database=Reunio")]
    [InlineData("Server=db.example.com\\SQLEXPRESS;Database=Reunio")]
    [InlineData("Database=Reunio")]
    [InlineData("")]
    [InlineData("this is not a connection string")]
    [InlineData(null)]
    public void Remote_or_unknown_servers_are_not_local(string? connectionString) =>
        Assert.False(DevelopmentDataSeeder.IsLocalDatabase(connectionString));

    [Fact]
    public async Task The_startup_seeding_refuses_to_write_into_a_remote_database()
    {
        // Nothing listens there and nothing may be attempted: the guard answers before any connection is opened.
        await using var services = Services(
            "Server=tcp:sql-reunio-dev.database.windows.net,1433;Database=ReunioDb;User ID=x;Password=y;Connect Timeout=1");
        var started = DateTime.UtcNow;

        var inserted = await DevelopmentDataSeeder.SeedAsync(
            services, new TestEnvironment(Environments.Development, Path.GetTempPath()), NullLogger.Instance);

        Assert.Equal(0, inserted);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task The_startup_seeding_does_not_stop_the_application_when_the_database_is_unavailable()
    {
        var missing = database.ConnectionString.Replace("ReunioTests_", "ReunioTests_DoesNotExist_");
        await using var services = Services(missing);

        var inserted = await DevelopmentDataSeeder.SeedAsync(
            services, new TestEnvironment(Environments.Development, Path.GetTempPath()), NullLogger.Instance);

        Assert.Equal(0, inserted);
    }

    // ---------- The seed data in use ----------

    [Fact]
    public async Task Around_central_bucharest_the_default_search_finds_the_active_bucharest_organizations_nearest_first()
    {
        await SeedAsync();

        var result = await NearbyAsync(BucharestLat, BucharestLon, radiusKm: 50);

        Assert.Equal(
            [OrganizationSeedData.IdOf(8), OrganizationSeedData.IdOf(3), OrganizationSeedData.IdOf(13), OrganizationSeedData.IdOf(14)],
            Ids(result));
        Assert.True(result.Select(organization => organization.DistanceKm!.Value).SequenceEqual(
            result.Select(organization => organization.DistanceKm!.Value).Order()));
        Assert.DoesNotContain(OrganizationSeedData.InactiveClinicId, Ids(result)); // 0.7 km away, but closed
        Assert.DoesNotContain(OrganizationSeedData.IdOf(15), Ids(result));         // Ploiești, 57 km
        Assert.InRange(result[0].DistanceKm!.Value, 1.0, 2.0);
        Assert.InRange(result[^1].DistanceKm!.Value, 9.0, 11.0);
    }

    [Fact]
    public async Task A_wider_radius_reaches_ploiesti_and_a_narrow_one_only_the_closest()
    {
        await SeedAsync();

        Assert.Contains(OrganizationSeedData.IdOf(15), Ids(await NearbyAsync(BucharestLat, BucharestLon, radiusKm: 60)));
        Assert.Equal([OrganizationSeedData.IdOf(8)], Ids(await NearbyAsync(BucharestLat, BucharestLon, radiusKm: 3)));
    }

    [Fact]
    public async Task The_type_filter_works_on_the_seed_data()
    {
        await SeedAsync();

        var clinics = await NearbyAsync(BucharestLat, BucharestLon, type: OrganizationType.VeterinaryClinic);
        var ngos = await NearbyAsync(BucharestLat, BucharestLon, type: OrganizationType.NGO);

        Assert.Equal([OrganizationSeedData.IdOf(8)], Ids(clinics));
        Assert.Equal(
            [OrganizationSeedData.IdOf(3), OrganizationSeedData.IdOf(13), OrganizationSeedData.IdOf(14)], Ids(ngos));
    }

    [Fact]
    public async Task Far_from_everything_the_result_is_empty()
    {
        await SeedAsync();

        Assert.Empty(await NearbyAsync(DeltaLat, DeltaLon, radiusKm: 50));
        Assert.Empty(await NearbyAsync(DeltaLat, DeltaLon, radiusKm: 90));
        Assert.NotEmpty(await NearbyAsync(DeltaLat, DeltaLon, radiusKm: 100)); // Constanța is about 95 km away
    }

    [Fact]
    public async Task Other_cities_have_their_own_organizations()
    {
        await SeedAsync();

        var cluj = await NearbyAsync(46.7712, 23.6236, radiusKm: 20);
        var sibiu = await NearbyAsync(45.7983, 24.1256, radiusKm: 20);

        Assert.Equal(3, cluj.Count);
        Assert.Equal(2, sibiu.Count);
        Assert.Contains(cluj, organization => organization.Type == OrganizationType.NGO);
        Assert.Contains(cluj, organization => organization.Type == OrganizationType.VeterinaryClinic);
    }

    [Fact]
    public async Task Every_active_seed_organization_can_be_fetched_by_id_and_the_inactive_one_cannot()
    {
        await SeedAsync();
        await using var db = database.NewContext();
        var service = new OrganizationService(db);

        foreach (var organization in OrganizationSeedData.Create().Where(organization => organization.IsActive))
        {
            var dto = await service.GetAsync(organization.Id, CancellationToken.None);
            Assert.Equal(organization.Name, dto.Name);
            Assert.Equal(organization.Type, dto.Type);
        }

        await Assert.ThrowsAsync<Reunio.Api.Common.NotFoundException>(
            () => service.GetAsync(OrganizationSeedData.InactiveClinicId, CancellationToken.None));
    }
}
