using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Map;
using Reunio.Api.DTOs.Organizations;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services;
using Reunio.Api.Services.Mapping;

namespace Reunio.Api.Tests;

/// <summary>
/// DIRECT SERVICE TESTS: the real MapService, PostMapper and EF Core on a real (temporary LocalDB) database, called
/// without HTTP. Status codes and JSON are covered by MapHttpTests. Only blob URLs are faked (no Azure, no disk).
/// The database lives as long as the class (the fixture drops it); every test starts from empty tables.
/// </summary>
public sealed class MapServiceTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private const double Lat = 44.5;
    private const double Lon = 26.5;

    private readonly TestTime _time = new();
    private readonly FakeBlobStorage _blobs = new();
    private readonly List<ReunioDbContext> _contexts = [];

    public async Task InitializeAsync()
    {
        await using var db = database.NewContext();
        await db.Posts.ExecuteDeleteAsync();
        await db.Users.ExecuteDeleteAsync();
        await db.Organizations.ExecuteDeleteAsync();
    }

    public async Task DisposeAsync()
    {
        foreach (var context in _contexts)
        {
            await context.DisposeAsync();
        }
    }

    // =====================================================================================
    // Helpers
    // =====================================================================================

    private ReunioDbContext NewContext(params IInterceptor[] interceptors)
    {
        var context = database.NewContext(interceptors);
        _contexts.Add(context);
        return context;
    }

    private MapService Service(params IInterceptor[] interceptors) => new(
        NewContext(interceptors),
        new PostMapper(_blobs, Options.Create(new StorageOptions())),
        _time);

    private async Task<User> NewUserAsync(string name = "Test user", bool deleted = false, string? email = null)
    {
        var user = new User
        {
            ExternalUserId = $"ext-{Guid.NewGuid():N}",
            DisplayName = name,
            Email = email,
        };
        if (deleted)
        {
            user.Anonymize(_time.Now);
        }

        await using var db = database.NewContext();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<Post> SeedPostAsync(
        User author, PostType type = PostType.Lost, int minutesAgo = 10, Action<Post>? configure = null)
    {
        var post = new Post
        {
            AuthorId = author.Id,
            Type = type,
            Species = AnimalSpecies.Dog,
            AnimalName = type == PostType.Lost ? "Rex" : null,
            Latitude = Lat,
            Longitude = Lon,
            IncidentAt = _time.Now.AddDays(-1),
            Status = PostStatus.Active,
            CreatedAt = _time.Now.AddMinutes(-minutesAgo),
            UpdatedAt = _time.Now.AddMinutes(-minutesAgo),
        };
        configure?.Invoke(post);

        await using var db = database.NewContext();
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post;
    }

    private async Task SeedImagesAsync(Post post, params int[] sortOrders)
    {
        await using var db = database.NewContext();
        db.PostImages.AddRange(sortOrders.Select(order => new PostImage
        {
            PostId = post.Id,
            BlobName = $"posts/{post.Id:N}/{order}.jpg",
            ContentType = "image/jpeg",
            SortOrder = order,
        }));
        await db.SaveChangesAsync();
    }

    private async Task SeedBookmarkAsync(User user, Post post)
    {
        await using var db = database.NewContext();
        db.SavedPosts.Add(new SavedPost { UserId = user.Id, PostId = post.Id, SavedAt = _time.Now });
        await db.SaveChangesAsync();
    }

    private async Task<Organization> SeedOrganizationAsync(
        string name, OrganizationType type = OrganizationType.NGO, bool isActive = true,
        double? latitude = null, double? longitude = null, Action<Organization>? configure = null)
    {
        var organization = new Organization
        {
            Name = name,
            Type = type,
            Address = $"{name} street 1",
            City = "Hidden City",
            Latitude = latitude ?? Lat,
            Longitude = longitude ?? Lon,
            Phone = "+40 700 000 000",
            Email = "private-org@example.test",
            Website = "https://example.org",
            OpeningHours = "Mon–Fri 09:00–17:00",
            IsActive = isActive,
        };
        configure?.Invoke(organization);

        await using var db = database.NewContext();
        db.Organizations.Add(organization);
        await db.SaveChangesAsync();
        return organization;
    }

    /// <summary>A viewport around <see cref="Lat"/> / <see cref="Lon"/> (44–45, 26–27).</summary>
    private static MapQueryDto Box(Action<MapQueryDto>? configure = null)
    {
        var query = new MapQueryDto
        {
            MinLatitude = 44,
            MaxLatitude = 45,
            MinLongitude = 26,
            MaxLongitude = 27,
        };
        configure?.Invoke(query);
        return query;
    }

    private async Task<MapResponseDto> MarkersAsync(Guid userId, Action<MapQueryDto>? configure = null) =>
        await Service().GetMarkersAsync(userId, Box(configure), CancellationToken.None);

    private static List<Guid> PostIds(MapResponseDto response) => response.Posts.Select(post => post.Id).ToList();

    private static List<Guid> OrgIds(MapResponseDto response) => response.Organizations.Select(organization => organization.Id).ToList();

    private static CancellationToken Cancelled()
    {
        var source = new CancellationTokenSource();
        source.Cancel();
        return source.Token;
    }

    /// <summary>Counts the queries a call sends to the database (N+1 detection).</summary>
    private sealed class QueryCounter : DbCommandInterceptor
    {
        private int _count;

        public int Count => _count;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _count);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    // =====================================================================================
    // Posts: active, order, bounds
    // =====================================================================================

    [Fact]
    public async Task An_empty_viewport_returns_empty_lists()
    {
        var viewer = await NewUserAsync();

        var response = await MarkersAsync(viewer.Id);

        Assert.NotNull(response.Posts);
        Assert.NotNull(response.Organizations);
        Assert.Empty(response.Posts);
        Assert.Empty(response.Organizations);
    }

    [Fact]
    public async Task Only_active_posts_inside_the_box_are_returned_newest_first()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var oldest = await SeedPostAsync(author, minutesAgo: 30);
        var newest = await SeedPostAsync(author, PostType.Found, minutesAgo: 1);
        var middle = await SeedPostAsync(author, minutesAgo: 15);
        await SeedPostAsync(author, minutesAgo: 5, configure: post =>
        {
            post.Status = PostStatus.Resolved;
            post.ResolvedAt = _time.Now.AddMinutes(-2);
        });
        await SeedPostAsync(author, minutesAgo: 2, configure: post =>
        {
            post.Latitude = 50;
            post.Longitude = 10;
        });

        var response = await MarkersAsync(viewer.Id);

        Assert.Equal([newest.Id, middle.Id, oldest.Id], PostIds(response));
        Assert.All(response.Posts, post => Assert.Equal(PostStatus.Active, post.Status));
    }

    [Fact]
    public async Task Posts_on_the_edges_of_the_box_are_included_and_posts_just_outside_are_not()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var southWest = await SeedPostAsync(author, minutesAgo: 4, configure: post =>
        {
            post.Latitude = 44;
            post.Longitude = 26;
        });
        var northEast = await SeedPostAsync(author, minutesAgo: 3, configure: post =>
        {
            post.Latitude = 45;
            post.Longitude = 27;
        });
        await SeedPostAsync(author, minutesAgo: 2, configure: post => post.Latitude = 43.9);
        await SeedPostAsync(author, minutesAgo: 1, configure: post => post.Longitude = 27.1);

        var response = await MarkersAsync(viewer.Id);

        Assert.Equal([northEast.Id, southWest.Id], PostIds(response));
    }

    [Fact]
    public async Task A_point_in_the_corner_of_the_box_is_included()
    {
        // The map contract is the rectangle itself. A corner is inside it (nearby-organizations drops corners
        // that fall outside the circle; this query does not).
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var corner = await SeedPostAsync(author, configure: post =>
        {
            post.Latitude = 45;
            post.Longitude = 26;
        });

        var response = await MarkersAsync(viewer.Id);

        Assert.Equal([corner.Id], PostIds(response));
    }

    [Fact]
    public async Task Posts_at_the_geographic_extremes_are_returned_for_a_world_viewport()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var northEast = await SeedPostAsync(author, minutesAgo: 1, configure: post =>
        {
            post.Latitude = 90;
            post.Longitude = 180;
        });
        var southWest = await SeedPostAsync(author, minutesAgo: 2, configure: post =>
        {
            post.Latitude = -90;
            post.Longitude = -180;
        });

        var response = await Service().GetMarkersAsync(viewer.Id, new MapQueryDto
        {
            MinLatitude = -90,
            MaxLatitude = 90,
            MinLongitude = -180,
            MaxLongitude = 180,
        }, CancellationToken.None);

        Assert.Equal([northEast.Id, southWest.Id], PostIds(response));
    }

    [Fact]
    public async Task The_post_cap_keeps_the_newest_and_drops_the_oldest()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var posts = new List<Post>();
        for (var index = 0; index <= MapService.MaxPosts; index++)
        {
            posts.Add(new Post
            {
                AuthorId = author.Id,
                Type = PostType.Lost,
                Species = AnimalSpecies.Dog,
                AnimalName = "Rex",
                Latitude = Lat,
                Longitude = Lon,
                IncidentAt = _time.Now.AddHours(-1),
                CreatedAt = _time.Now.AddMinutes(-index),
                UpdatedAt = _time.Now.AddMinutes(-index),
            });
        }

        await using (var db = database.NewContext())
        {
            db.Posts.AddRange(posts);
            await db.SaveChangesAsync();
        }

        var response = await MarkersAsync(viewer.Id);

        Assert.Equal(MapService.MaxPosts, response.Posts.Count);
        Assert.Equal(posts[0].Id, response.Posts[0].Id);
        Assert.Equal(posts[MapService.MaxPosts - 1].Id, response.Posts[^1].Id);
        Assert.DoesNotContain(response.Posts, post => post.Id == posts[MapService.MaxPosts].Id);
    }

    [Fact]
    public async Task Posts_with_the_same_timestamp_keep_a_stable_order()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var when = _time.Now.AddMinutes(-5);
        var first = await SeedPostAsync(author, minutesAgo: 5, configure: post => post.CreatedAt = when);
        var second = await SeedPostAsync(author, minutesAgo: 5, configure: post => post.CreatedAt = when);
        var newer = await SeedPostAsync(author, minutesAgo: 1);

        var once = PostIds(await MarkersAsync(viewer.Id));
        var twice = PostIds(await MarkersAsync(viewer.Id));

        Assert.Equal(once, twice);
        Assert.Equal(newer.Id, once[0]);
        Assert.Equal(
            new[] { first.Id, second.Id }.OrderBy(id => id).ToArray(),
            once.Skip(1).OrderBy(id => id).ToArray());
    }

    // =====================================================================================
    // Posts: filters
    // =====================================================================================

    [Fact]
    public async Task Post_categories_and_species_filter_together()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var lostDog = await SeedPostAsync(author, PostType.Lost, 5);
        var foundDog = await SeedPostAsync(author, PostType.Found, 4);
        var lostCat = await SeedPostAsync(author, PostType.Lost, 3, post => post.Species = AnimalSpecies.Cat);
        var foundUnknown = await SeedPostAsync(author, PostType.Found, 2, post => post.Species = AnimalSpecies.Unknown);

        var lost = await MarkersAsync(viewer.Id, query => query.IncludeFound = false);
        var found = await MarkersAsync(viewer.Id, query => query.IncludeLost = false);
        var cats = await MarkersAsync(viewer.Id, query => query.Species = AnimalSpecies.Cat);
        var unknown = await MarkersAsync(viewer.Id, query => query.Species = AnimalSpecies.Unknown);
        var foundDogs = await MarkersAsync(viewer.Id, query =>
        {
            query.IncludeLost = false;
            query.Species = AnimalSpecies.Dog;
        });
        var neither = await MarkersAsync(viewer.Id, query =>
        {
            query.IncludeLost = false;
            query.IncludeFound = false;
        });

        Assert.Equal([lostCat.Id, lostDog.Id], PostIds(lost));
        Assert.Equal([foundUnknown.Id, foundDog.Id], PostIds(found));
        Assert.Equal([lostCat.Id], PostIds(cats));
        Assert.Equal([foundUnknown.Id], PostIds(unknown)); // exact species, not a wildcard
        Assert.Equal([foundDog.Id], PostIds(foundDogs));
        Assert.Empty(neither.Posts);
    }

    [Fact]
    public async Task The_period_filter_is_a_rolling_window_on_the_incident_time()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var today = await SeedPostAsync(author, minutesAgo: 50, configure: post => post.IncidentAt = _time.Now.AddHours(-12));
        var thisWeek = await SeedPostAsync(author, minutesAgo: 40, configure: post => post.IncidentAt = _time.Now.AddDays(-3));
        var thisMonth = await SeedPostAsync(author, minutesAgo: 30, configure: post => post.IncidentAt = _time.Now.AddDays(-20));
        var old = await SeedPostAsync(author, minutesAgo: 1, configure: post => post.IncidentAt = _time.Now.AddDays(-60));

        var day = await MarkersAsync(viewer.Id, query => query.Period = DatePeriod.Today);
        var week = await MarkersAsync(viewer.Id, query => query.Period = DatePeriod.Last7Days);
        var month = await MarkersAsync(viewer.Id, query => query.Period = DatePeriod.Last30Days);
        var any = await MarkersAsync(viewer.Id);

        Assert.Equal([today.Id], PostIds(day));
        Assert.Equal([thisWeek.Id, today.Id], PostIds(week));
        Assert.Equal([thisMonth.Id, thisWeek.Id, today.Id], PostIds(month));
        Assert.Equal([old.Id, thisMonth.Id, thisWeek.Id, today.Id], PostIds(any));
    }

    [Fact]
    public async Task Category_species_period_and_the_box_all_apply()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var match = await SeedPostAsync(author, PostType.Lost, 3, post =>
        {
            post.Species = AnimalSpecies.Cat;
            post.IncidentAt = _time.Now.AddDays(-2);
        });
        await SeedPostAsync(author, PostType.Found, 2, post =>
        {
            post.Species = AnimalSpecies.Cat;
            post.IncidentAt = _time.Now.AddDays(-2);
        });
        await SeedPostAsync(author, PostType.Lost, 2, post =>
        {
            post.Species = AnimalSpecies.Dog;
            post.IncidentAt = _time.Now.AddDays(-2);
        });
        await SeedPostAsync(author, PostType.Lost, 2, post =>
        {
            post.Species = AnimalSpecies.Cat;
            post.IncidentAt = _time.Now.AddDays(-20);
        });
        await SeedPostAsync(author, PostType.Lost, 2, post =>
        {
            post.Species = AnimalSpecies.Cat;
            post.IncidentAt = _time.Now.AddDays(-2);
            post.Latitude = 50;
        });
        await SeedPostAsync(author, PostType.Lost, 2, post =>
        {
            post.Species = AnimalSpecies.Cat;
            post.IncidentAt = _time.Now.AddDays(-2);
            post.Status = PostStatus.Resolved;
            post.ResolvedAt = _time.Now;
        });

        var response = await MarkersAsync(viewer.Id, query =>
        {
            query.IncludeFound = false;
            query.Species = AnimalSpecies.Cat;
            query.Period = DatePeriod.Last7Days;
        });

        Assert.Equal([match.Id], PostIds(response));
    }

    // =====================================================================================
    // Posts: summary, privacy, blur
    // =====================================================================================

    [Fact]
    public async Task A_marker_carries_the_summary_a_report_card_needs_and_nothing_private()
    {
        var author = await NewUserAsync("Ana", email: "secret-user@example.test");
        await using (var db = database.NewContext())
        {
            var stored = await db.Users.SingleAsync(user => user.Id == author.Id);
            stored.ProfileImageBlobName = "profiles/ana.jpg";
            await db.SaveChangesAsync();
        }

        var viewer = await NewUserAsync();
        var other = await NewUserAsync();
        var post = await SeedPostAsync(author, configure: post =>
        {
            post.Breed = "Labrador";
            post.Description = new string('a', 140) + "TAIL-SECRET-NOT-ON-MAP";
            post.IdentifyingDetails = "MICROCHIP-SECRET";
            post.LocationDescription = "Parcul Tineretului";
            post.AnimalName = "Rex";
        });
        await SeedImagesAsync(post, 1, 0);
        await SeedBookmarkAsync(viewer, post);
        await SeedBookmarkAsync(other, post);

        await using (var db = database.NewContext())
        {
            db.Comments.Add(new Comment
            {
                PostId = post.Id,
                AuthorId = other.Id,
                Text = "comment-secret-text",
            });
            await db.SaveChangesAsync();
        }

        var item = Assert.Single((await MarkersAsync(viewer.Id)).Posts);

        Assert.Equal(post.Id, item.Id);
        Assert.Equal(PostType.Lost, item.Type);
        Assert.Equal(PostStatus.Active, item.Status);
        Assert.Equal(AnimalSpecies.Dog, item.Species);
        Assert.Equal("Rex", item.AnimalName);
        Assert.Equal("Labrador", item.Breed);
        Assert.Equal(new string('a', 140), item.ShortDescription);
        Assert.Equal("Parcul Tineretului", item.LocationDescription);
        Assert.Equal(post.Latitude, item.Latitude);
        Assert.Equal(post.Longitude, item.Longitude);
        Assert.False(item.IsLocationApproximate);
        Assert.Equal(post.IncidentAt, item.IncidentAt);
        Assert.Equal(post.CreatedAt, item.CreatedAt);
        Assert.Equal($"https://blobs.test/PostImages/posts/{post.Id:N}/0.jpg", item.MainImageUrl);
        Assert.True(item.IsSaved);
        Assert.Equal(author.Id, item.Author.Id);
        Assert.Equal("Ana", item.Author.DisplayName);
        Assert.Equal("https://blobs.test/ProfileImages/profiles/ana.jpg", item.Author.ProfileImageUrl);
        Assert.False(item.Author.IsDeleted);

        var json = JsonSerializer.Serialize(item);
        Assert.DoesNotContain("secret-user@example.test", json);
        Assert.DoesNotContain("MICROCHIP-SECRET", json);
        Assert.DoesNotContain("TAIL-SECRET-NOT-ON-MAP", json);
        Assert.DoesNotContain("comment-secret-text", json);
        Assert.DoesNotContain(author.ExternalUserId, json);
        Assert.DoesNotContain("email", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            typeof(PostSummaryDto).GetProperties().Select(property => property.Name),
            name => name is "Email" or "ExternalUserId" or "IdentifyingDetails" or "Description");
    }

    [Fact]
    public async Task Another_users_bookmark_does_not_mark_the_post_saved_for_the_viewer()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var other = await NewUserAsync();
        var post = await SeedPostAsync(author);
        await SeedBookmarkAsync(other, post);

        var forViewer = Assert.Single((await MarkersAsync(viewer.Id)).Posts);
        var forOther = Assert.Single((await MarkersAsync(other.Id)).Posts);

        Assert.False(forViewer.IsSaved);
        Assert.True(forOther.IsSaved);
    }

    [Fact]
    public async Task Owners_and_other_users_receive_the_exact_coordinates()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var post = await SeedPostAsync(author, configure: stored =>
        {
            stored.IsLocationApproximate = true;
            stored.Latitude = 44.426812345;
            stored.Longitude = 26.102512345;
        });

        var seenByViewer = Assert.Single((await MarkersAsync(viewer.Id)).Posts);
        var seenByAuthor = Assert.Single((await MarkersAsync(author.Id)).Posts);

        Assert.True(seenByViewer.IsLocationApproximate);
        Assert.Equal(post.Latitude, seenByViewer.Latitude);
        Assert.Equal(post.Longitude, seenByViewer.Longitude);
        Assert.Equal(seenByViewer.Latitude, seenByAuthor.Latitude);
        Assert.Equal(seenByViewer.Longitude, seenByAuthor.Longitude);

        await using var db = database.NewContext();
        var stored = await db.Posts.AsNoTracking().SingleAsync(candidate => candidate.Id == post.Id);
        Assert.Equal(44.426812345, stored.Latitude);
        Assert.Equal(26.102512345, stored.Longitude);
    }

    [Fact]
    public async Task The_viewport_uses_the_exact_coordinates()
    {
        const double latitude = 44.426812345;
        const double longitude = 26.102512345;
        // The removed ~550 m grid. A viewport on that cell, and not on the stored point, must miss the post.
        const double cell = 0.005;
        var snappedLat = Math.Floor(latitude / cell) * cell + cell / 2;
        var snappedLon = Math.Floor(longitude / cell) * cell + cell / 2;

        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var post = await SeedPostAsync(author, configure: stored =>
        {
            stored.IsLocationApproximate = true;
            stored.Latitude = latitude;
            stored.Longitude = longitude;
        });

        var onThePoint = await MarkersAsync(viewer.Id, query =>
        {
            query.MinLatitude = latitude - 0.0002;
            query.MaxLatitude = latitude + 0.0002;
            query.MinLongitude = longitude - 0.0002;
            query.MaxLongitude = longitude + 0.0002;
        });
        var marker = Assert.Single(onThePoint.Posts);
        Assert.Equal(post.Id, marker.Id);
        Assert.Equal(latitude, marker.Latitude);
        Assert.Equal(longitude, marker.Longitude);

        const double half = 0.00015;
        Assert.True(Math.Abs(snappedLat - latitude) > half * 2);
        var onTheOldCell = await MarkersAsync(viewer.Id, query =>
        {
            query.MinLatitude = snappedLat - half;
            query.MaxLatitude = snappedLat + half;
            query.MinLongitude = snappedLon - 0.001;
            query.MaxLongitude = snappedLon + 0.001;
        });
        Assert.Empty(onTheOldCell.Posts);
    }

    [Fact]
    public async Task Posts_of_a_deleted_user_stay_on_the_map_marked_as_deleted()
    {
        var gone = await NewUserAsync(deleted: true);
        var viewer = await NewUserAsync();
        await SeedPostAsync(gone);

        var item = Assert.Single((await MarkersAsync(viewer.Id)).Posts);

        Assert.True(item.Author.IsDeleted);
        Assert.Equal("Deleted user", item.Author.DisplayName);
        Assert.Null(item.Author.ProfileImageUrl);
    }

    // =====================================================================================
    // Organizations
    // =====================================================================================

    [Fact]
    public async Task Organizations_inside_the_box_are_ordered_by_name_and_carry_no_distance()
    {
        var viewer = await NewUserAsync();
        // Inserted out of alphabetical order, and the nearest one to the centre is not first.
        var zulu = await SeedOrganizationAsync("Zulu", latitude: Lat, longitude: Lon);
        var alpha = await SeedOrganizationAsync("Alpha", latitude: 45, longitude: 26);
        var bravo = await SeedOrganizationAsync("Bravo", OrganizationType.VeterinaryClinic, latitude: 44, longitude: 27);

        var response = await MarkersAsync(viewer.Id);

        Assert.Equal([alpha.Id, bravo.Id, zulu.Id], OrgIds(response));
        Assert.All(response.Organizations, organization => Assert.Null(organization.DistanceKm));
        Assert.Equal("Alpha street 1", response.Organizations[0].Address);
        Assert.Equal("+40 700 000 000", response.Organizations[0].Phone);
        Assert.Equal("https://example.org", response.Organizations[0].Website);
        Assert.Equal("Mon–Fri 09:00–17:00", response.Organizations[0].OpeningHours);
        Assert.Equal(OrganizationType.VeterinaryClinic, response.Organizations[1].Type);
    }

    [Fact]
    public async Task Organizations_on_the_edges_are_included_and_those_just_outside_are_not()
    {
        var viewer = await NewUserAsync();
        var edge = await SeedOrganizationAsync("Edge", latitude: 44, longitude: 27);
        await SeedOrganizationAsync("North", latitude: 45.1, longitude: Lon);
        await SeedOrganizationAsync("West", latitude: Lat, longitude: 25.9);

        var response = await MarkersAsync(viewer.Id);

        Assert.Equal([edge.Id], OrgIds(response));
    }

    [Fact]
    public async Task Inactive_organizations_are_never_returned()
    {
        var viewer = await NewUserAsync();
        var open = await SeedOrganizationAsync("Open");
        await SeedOrganizationAsync("Closed", isActive: false);

        var response = await MarkersAsync(viewer.Id);

        Assert.Equal([open.Id], OrgIds(response));
    }

    [Fact]
    public async Task Organization_categories_filter_by_type()
    {
        var viewer = await NewUserAsync();
        var ngo = await SeedOrganizationAsync("Rescue", OrganizationType.NGO);
        var clinic = await SeedOrganizationAsync("Clinic", OrganizationType.VeterinaryClinic);

        var ngos = await MarkersAsync(viewer.Id, query => query.IncludeClinics = false);
        var clinics = await MarkersAsync(viewer.Id, query => query.IncludeNgos = false);
        var neither = await MarkersAsync(viewer.Id, query =>
        {
            query.IncludeNgos = false;
            query.IncludeClinics = false;
        });
        var both = await MarkersAsync(viewer.Id);

        Assert.Equal([ngo.Id], OrgIds(ngos));
        Assert.Equal([clinic.Id], OrgIds(clinics));
        Assert.Empty(neither.Organizations);
        Assert.Equal([clinic.Id, ngo.Id], OrgIds(both)); // Clinic, then Rescue
    }

    [Fact]
    public async Task Organizations_do_not_leak_private_fields()
    {
        var viewer = await NewUserAsync();
        await SeedOrganizationAsync("Shelter");

        var organization = Assert.Single((await MarkersAsync(viewer.Id)).Organizations);
        var json = JsonSerializer.Serialize(organization);

        Assert.DoesNotContain("private-org@example.test", json);
        Assert.DoesNotContain("Hidden City", json);
        Assert.DoesNotContain(
            typeof(OrganizationSummaryDto).GetProperties().Select(property => property.Name),
            name => name is "Email" or "City" or "IsActive");
    }

    [Fact]
    public async Task The_organization_cap_keeps_the_first_names()
    {
        var viewer = await NewUserAsync();
        var organizations = new List<Organization>();
        for (var index = 0; index <= MapService.MaxOrganizations; index++)
        {
            organizations.Add(new Organization
            {
                Name = $"N{index:D4}",
                Type = OrganizationType.NGO,
                Address = "Street 1",
                Latitude = Lat,
                Longitude = Lon,
            });
        }

        await using (var db = database.NewContext())
        {
            db.Organizations.AddRange(organizations);
            await db.SaveChangesAsync();
        }

        var response = await MarkersAsync(viewer.Id);

        Assert.Equal(MapService.MaxOrganizations, response.Organizations.Count);
        Assert.Equal("N0000", response.Organizations[0].Name);
        Assert.Equal($"N{MapService.MaxOrganizations - 1:D4}", response.Organizations[^1].Name);
        Assert.DoesNotContain(response.Organizations, organization => organization.Name == $"N{MapService.MaxOrganizations:D4}");
    }

    [Fact]
    public async Task The_two_caps_are_independent()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var posts = Enumerable.Range(0, 3).Select(index => new Post
        {
            AuthorId = author.Id,
            Type = PostType.Lost,
            Species = AnimalSpecies.Dog,
            AnimalName = "Rex",
            Latitude = Lat,
            Longitude = Lon,
            IncidentAt = _time.Now.AddHours(-1),
            CreatedAt = _time.Now.AddMinutes(-index),
            UpdatedAt = _time.Now.AddMinutes(-index),
        }).ToList();
        var organizations = Enumerable.Range(0, 3).Select(index => new Organization
        {
            Name = $"Org {index}",
            Type = OrganizationType.NGO,
            Address = "Street 1",
            Latitude = Lat,
            Longitude = Lon,
        }).ToList();

        await using (var db = database.NewContext())
        {
            db.Posts.AddRange(posts);
            db.Organizations.AddRange(organizations);
            await db.SaveChangesAsync();
        }

        var response = await MarkersAsync(viewer.Id);

        Assert.Equal(3, response.Posts.Count);
        Assert.Equal(3, response.Organizations.Count);
    }

    [Fact]
    public async Task A_post_filter_does_not_hide_organizations_and_the_reverse()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var post = await SeedPostAsync(author, configure: post => post.Species = AnimalSpecies.Cat);
        var organization = await SeedOrganizationAsync("Shelter");

        var cats = await MarkersAsync(viewer.Id, query => query.Species = AnimalSpecies.Dog);
        var noPosts = await MarkersAsync(viewer.Id, query =>
        {
            query.IncludeLost = false;
            query.IncludeFound = false;
        });
        var noOrganizations = await MarkersAsync(viewer.Id, query =>
        {
            query.IncludeNgos = false;
            query.IncludeClinics = false;
        });

        Assert.Empty(cats.Posts);
        Assert.Equal([organization.Id], OrgIds(cats));
        Assert.Empty(noPosts.Posts);
        Assert.Equal([organization.Id], OrgIds(noPosts));
        Assert.Equal([post.Id], PostIds(noOrganizations));
        Assert.Empty(noOrganizations.Organizations);
    }

    // =====================================================================================
    // Queries
    // =====================================================================================

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public async Task The_map_costs_two_queries_however_many_markers_it_returns(int count)
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        for (var index = 1; index <= count; index++)
        {
            var post = await SeedPostAsync(author, minutesAgo: index);
            await SeedImagesAsync(post, 0, 1);
            await SeedOrganizationAsync($"Shelter {index:D2}", latitude: Lat + index * 0.01);
        }

        var counter = new QueryCounter();
        var response = await Service(counter).GetMarkersAsync(viewer.Id, Box(), CancellationToken.None);

        Assert.Equal(count, response.Posts.Count);
        Assert.Equal(count, response.Organizations.Count);
        Assert.All(response.Posts, post => Assert.NotNull(post.MainImageUrl));
        Assert.Equal(2, counter.Count);
    }

    [Fact]
    public async Task An_empty_viewport_still_costs_two_queries()
    {
        var viewer = await NewUserAsync();
        var counter = new QueryCounter();

        var response = await Service(counter).GetMarkersAsync(viewer.Id, Box(), CancellationToken.None);

        Assert.Empty(response.Posts);
        Assert.Empty(response.Organizations);
        Assert.Equal(2, counter.Count);
    }

    [Fact]
    public async Task A_category_that_is_off_is_not_queried()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        await SeedPostAsync(author);
        await SeedOrganizationAsync("Shelter");

        var postsOnly = new QueryCounter();
        var posts = await Service(postsOnly).GetMarkersAsync(viewer.Id, Box(query =>
        {
            query.IncludeNgos = false;
            query.IncludeClinics = false;
        }), CancellationToken.None);

        var organizationsOnly = new QueryCounter();
        var organizations = await Service(organizationsOnly).GetMarkersAsync(viewer.Id, Box(query =>
        {
            query.IncludeLost = false;
            query.IncludeFound = false;
        }), CancellationToken.None);

        var nothing = new QueryCounter();
        var empty = await Service(nothing).GetMarkersAsync(viewer.Id, Box(query =>
        {
            query.IncludeLost = false;
            query.IncludeFound = false;
            query.IncludeNgos = false;
            query.IncludeClinics = false;
        }), CancellationToken.None);

        Assert.Single(posts.Posts);
        Assert.Empty(posts.Organizations);
        Assert.Equal(1, postsOnly.Count);
        Assert.Empty(organizations.Posts);
        Assert.Single(organizations.Organizations);
        Assert.Equal(1, organizationsOnly.Count);
        Assert.Empty(empty.Posts);
        Assert.Empty(empty.Organizations);
        Assert.Equal(0, nothing.Count);
    }

    [Fact]
    public async Task The_map_does_not_track_entities()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var post = await SeedPostAsync(author);
        await SeedImagesAsync(post, 0);
        await SeedOrganizationAsync("Shelter");

        await using var db = database.NewContext();
        var service = new MapService(db, new PostMapper(_blobs, Options.Create(new StorageOptions())), _time);
        await service.GetMarkersAsync(viewer.Id, Box(), CancellationToken.None);

        Assert.Empty(db.ChangeTracker.Entries());
    }

    // =====================================================================================
    // Invalid input
    // =====================================================================================

    [Theory]
    [InlineData(90.0001, 91, 26, 27)]
    [InlineData(-91, 10, 26, 27)]
    [InlineData(44, 90.0001, 26, 27)]
    [InlineData(44, 45, 181, 182)]
    [InlineData(44, 45, -181, 26)]
    [InlineData(44, 45, 26, 181)]
    [InlineData(double.NaN, 45, 26, 27)]
    [InlineData(44, double.PositiveInfinity, 26, 27)]
    [InlineData(44, 45, double.NegativeInfinity, 27)]
    [InlineData(44, 45, 26, double.NaN)]
    [InlineData(45, 44, 26, 27)]
    [InlineData(44, 45, 27, 26)]
    [InlineData(44, 44, 26, 27)]
    [InlineData(44, 45, 26, 26)]
    public async Task Invalid_coordinates_are_bad_requests(
        double minLatitude, double maxLatitude, double minLongitude, double maxLongitude)
    {
        var counter = new QueryCounter();
        var exception = await Assert.ThrowsAsync<BadRequestException>(() => Service(counter).GetMarkersAsync(
            Guid.NewGuid(),
            new MapQueryDto
            {
                MinLatitude = minLatitude,
                MaxLatitude = maxLatitude,
                MinLongitude = minLongitude,
                MaxLongitude = maxLongitude,
            },
            CancellationToken.None));

        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public async Task An_undefined_species_or_period_is_a_bad_request()
    {
        var viewer = await NewUserAsync();

        await Assert.ThrowsAsync<BadRequestException>(() =>
            MarkersAsync(viewer.Id, query => query.Species = (AnimalSpecies)99));
        await Assert.ThrowsAsync<BadRequestException>(() =>
            MarkersAsync(viewer.Id, query => query.Period = (DatePeriod)99));
    }

    [Fact]
    public async Task Every_coordinate_and_filter_problem_is_reported_at_once()
    {
        var exception = await Assert.ThrowsAsync<BadRequestException>(() => Service().GetMarkersAsync(
            Guid.NewGuid(),
            new MapQueryDto
            {
                MinLatitude = 100,
                MaxLatitude = -100,
                MinLongitude = 200,
                MaxLongitude = -200,
                Species = (AnimalSpecies)99,
                Period = (DatePeriod)99,
            },
            CancellationToken.None));

        Assert.Contains("minimum latitude", exception.Message);
        Assert.Contains("maximum latitude", exception.Message);
        Assert.Contains("minimum longitude", exception.Message);
        Assert.Contains("maximum longitude", exception.Message);
        Assert.Contains("MinLatitude must be less than MaxLatitude.", exception.Message);
        Assert.Contains("MinLongitude must be less than MaxLongitude.", exception.Message);
        Assert.Contains("species", exception.Message);
        Assert.Contains("period", exception.Message);
    }

    [Fact]
    public async Task The_edges_of_the_coordinate_ranges_are_valid()
    {
        var viewer = await NewUserAsync();

        var world = await Service().GetMarkersAsync(viewer.Id, new MapQueryDto
        {
            MinLatitude = -90,
            MaxLatitude = 90,
            MinLongitude = -180,
            MaxLongitude = 180,
        }, CancellationToken.None);
        var emptyCorner = await Service().GetMarkersAsync(viewer.Id, new MapQueryDto
        {
            MinLatitude = -90,
            MaxLatitude = -89,
            MinLongitude = -180,
            MaxLongitude = -179,
        }, CancellationToken.None);

        Assert.Empty(world.Posts);
        Assert.Empty(emptyCorner.Posts);
    }

    [Fact]
    public async Task A_missing_query_is_an_argument_error_and_does_not_touch_the_database()
    {
        var counter = new QueryCounter();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            Service(counter).GetMarkersAsync(Guid.NewGuid(), null!, CancellationToken.None));

        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public async Task A_cancelled_token_cancels_the_read()
    {
        var viewer = await NewUserAsync();
        await SeedPostAsync(await NewUserAsync());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Service().GetMarkersAsync(viewer.Id, Box(), Cancelled()));
    }
}
