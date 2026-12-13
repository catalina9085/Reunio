using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services;
using Reunio.Api.Services.Mapping;

namespace Reunio.Api.Tests;

/// <summary>
/// DIRECT SERVICE TESTS: the real PostService, PostMapper and EF Core on a real (temporary LocalDB) database, called
/// without HTTP. Status codes and JSON are covered by PostsHttpTests. Only blob URLs are faked (no Azure, no disk).
/// The database lives as long as the class (the fixture drops it); every test starts from empty tables.
/// </summary>
public sealed class PostServiceTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private const double Lat = 44.4268;
    private const double Lon = 26.1025;

    private readonly TestTime _time = new();
    private readonly FakeBlobStorage _blobs = new();
    private readonly List<ReunioDbContext> _contexts = [];

    public async Task InitializeAsync()
    {
        // Posts cascade to images, comments, bookmarks and reports; users can only go once their posts are gone.
        await using var db = database.NewContext();
        await db.Posts.ExecuteDeleteAsync();
        await db.Users.ExecuteDeleteAsync();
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

    private PostService Service(params IInterceptor[] interceptors) => new(
        NewContext(interceptors),
        new PostMapper(_blobs, Options.Create(new StorageOptions())),
        _time,
        NullLogger<PostService>.Instance);

    /// <summary>Always a fresh context: assertions never see what a previous tracker remembers.</summary>
    private ReunioDbContext Read() => NewContext();

    private DateTimeOffset Ago(int minutes) => _time.Now.AddMinutes(-minutes);

    private async Task<User> NewUserAsync(string name = "Test user", bool deleted = false)
    {
        var user = new User { ExternalUserId = $"ext-{Guid.NewGuid():N}", DisplayName = name };
        if (deleted)
        {
            user.Anonymize(_time.Now);
        }

        await using var db = database.NewContext();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<Post> SeedAsync(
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
            CreatedAt = Ago(minutesAgo),
            UpdatedAt = Ago(minutesAgo),
        };
        configure?.Invoke(post);

        await using var db = database.NewContext();
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post;
    }

    private static void Resolved(Post post, DateTimeOffset at)
    {
        post.Status = PostStatus.Resolved;
        post.ResolvedAt = at;
    }

    private async Task SeedBookmarkAsync(User user, Post post, DateTimeOffset savedAt)
    {
        await using var db = database.NewContext();
        db.SavedPosts.Add(new SavedPost { UserId = user.Id, PostId = post.Id, SavedAt = savedAt });
        await db.SaveChangesAsync();
    }

    private async Task<Post> ReloadAsync(Guid postId) =>
        await Read().Posts.AsNoTracking().SingleAsync(post => post.Id == postId);

    private static List<Guid> Ids(CursorPageDto<PostSummaryDto> page) => page.Items.Select(item => item.Id).ToList();

    private static CursorQueryDto Paging(int limit = 20, string? cursor = null) => new() { Limit = limit, Cursor = cursor };

    private static PostFeedQueryDto Feed(Action<PostFeedQueryDto>? configure = null)
    {
        var query = new PostFeedQueryDto();
        configure?.Invoke(query);
        return query;
    }

    private static UpdatePostRequestDto Edit(Post post, Action<UpdatePostRequestDto>? change = null)
    {
        var request = new UpdatePostRequestDto
        {
            Species = post.Species,
            AnimalName = post.AnimalName,
            Breed = post.Breed,
            IdentifyingDetails = post.IdentifyingDetails,
            Description = post.Description,
            Latitude = post.Latitude,
            Longitude = post.Longitude,
            LocationDescription = post.LocationDescription,
            IncidentAt = post.IncidentAt,
            IsLocationApproximate = post.IsLocationApproximate,
        };
        change?.Invoke(request);
        return request;
    }

    private static ReportPostRequestDto Report(ReportReason? reason = ReportReason.Spam, string? details = null) =>
        new() { Reason = reason, Details = details };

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

    /// <summary>Runs something (e.g. a competing insert) once, right before the service's own SaveChanges.</summary>
    private sealed class BeforeFirstSave(Func<Task> action) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await action();
            }

            return result;
        }
    }

    // =====================================================================================
    // Feed: content, order, pagination
    // =====================================================================================

    [Fact]
    public async Task An_empty_feed_is_an_empty_page_without_a_cursor()
    {
        var viewer = await NewUserAsync();

        var page = await Service().GetFeedAsync(viewer.Id, Feed(), CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task The_feed_has_only_active_posts_newest_first()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var oldest = await SeedAsync(author, minutesAgo: 30);
        var newest = await SeedAsync(author, PostType.Found, minutesAgo: 1);
        var middle = await SeedAsync(author, minutesAgo: 15);
        await SeedAsync(author, minutesAgo: 5, configure: post => Resolved(post, Ago(2)));

        var page = await Service().GetFeedAsync(viewer.Id, Feed(), CancellationToken.None);

        Assert.Equal([newest.Id, middle.Id, oldest.Id], Ids(page));
        Assert.All(page.Items, item => Assert.Equal(PostStatus.Active, item.Status));
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task The_feed_pages_with_a_cursor_without_gaps_or_repeats()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var posts = new List<Post>();
        for (var minutes = 1; minutes <= 5; minutes++)
        {
            posts.Add(await SeedAsync(author, minutesAgo: minutes)); // posts[0] is the newest
        }

        var first = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Limit = 2), CancellationToken.None);
        var second = await Service().GetFeedAsync(viewer.Id, Feed(q => { q.Limit = 2; q.Cursor = first.NextCursor; }), CancellationToken.None);
        var third = await Service().GetFeedAsync(viewer.Id, Feed(q => { q.Limit = 2; q.Cursor = second.NextCursor; }), CancellationToken.None);

        Assert.Equal([posts[0].Id, posts[1].Id], Ids(first));
        Assert.NotNull(first.NextCursor);
        Assert.Equal([posts[2].Id, posts[3].Id], Ids(second));
        Assert.NotNull(second.NextCursor);
        Assert.Equal([posts[4].Id], Ids(third));
        Assert.Null(third.NextCursor);
    }

    [Fact]
    public async Task A_page_that_ends_exactly_at_the_last_post_has_no_next_cursor_and_one_more_post_has_one()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        for (var minutes = 1; minutes <= 3; minutes++)
        {
            await SeedAsync(author, minutesAgo: minutes);
        }

        var exact = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Limit = 3), CancellationToken.None);
        var shortOfOne = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Limit = 2), CancellationToken.None);
        var rest = await Service().GetFeedAsync(viewer.Id, Feed(q => { q.Limit = 2; q.Cursor = shortOfOne.NextCursor; }), CancellationToken.None);

        Assert.Equal(3, exact.Items.Count);
        Assert.Null(exact.NextCursor);
        Assert.NotNull(shortOfOne.NextCursor);
        Assert.Single(rest.Items);
        Assert.Null(rest.NextCursor);
    }

    [Fact]
    public async Task Posts_created_at_the_same_instant_are_ordered_by_id_and_paged_without_gaps_or_repeats()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var sameInstant = Ago(5);
        for (var index = 0; index < 7; index++)
        {
            await SeedAsync(author, configure: post => { post.CreatedAt = sameInstant; });
        }

        var everything = Ids(await Service().GetFeedAsync(viewer.Id, Feed(q => q.Limit = 50), CancellationToken.None));

        var paged = new List<Guid>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var current = cursor;
            var page = await Service().GetFeedAsync(viewer.Id, Feed(q => { q.Limit = 2; q.Cursor = current; }), CancellationToken.None);
            paged.AddRange(Ids(page));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor is not null && pages < 10);

        Assert.Equal(7, everything.Distinct().Count());
        Assert.Equal(4, pages);
        Assert.Equal(everything, paged); // the same sequence whether read at once or page by page
    }

    [Fact]
    public async Task Posts_published_while_paging_do_not_shift_the_pages()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var posts = new List<Post>();
        for (var minutes = 2; minutes <= 6; minutes += 1)
        {
            posts.Add(await SeedAsync(author, minutesAgo: minutes)); // newest first: posts[0] = 2 min ago
        }

        var first = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Limit = 2), CancellationToken.None);
        var newcomer = await SeedAsync(author, minutesAgo: 0); // published after page 1 was read
        var oldest = await SeedAsync(author, minutesAgo: 60); // sorts after everything seen so far

        var second = await Service().GetFeedAsync(viewer.Id, Feed(q => { q.Limit = 2; q.Cursor = first.NextCursor; }), CancellationToken.None);
        var third = await Service().GetFeedAsync(viewer.Id, Feed(q => { q.Limit = 2; q.Cursor = second.NextCursor; }), CancellationToken.None);

        Assert.Equal([posts[2].Id, posts[3].Id], Ids(second));
        Assert.Equal([posts[4].Id, oldest.Id], Ids(third)); // the older post published meanwhile is picked up, nothing repeats
        Assert.Null(third.NextCursor);
        Assert.DoesNotContain(newcomer.Id, Ids(second).Concat(Ids(third))); // it belongs before page 1, which was already read
    }

    [Fact]
    public async Task A_post_resolved_between_pages_just_disappears_from_the_next_page()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var a = await SeedAsync(author, minutesAgo: 1);
        var b = await SeedAsync(author, minutesAgo: 2);
        var c = await SeedAsync(author, minutesAgo: 3);
        var d = await SeedAsync(author, minutesAgo: 4);

        var first = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Limit = 2), CancellationToken.None);
        await Service().ResolveAsync(author.Id, c.Id, CancellationToken.None);
        var second = await Service().GetFeedAsync(viewer.Id, Feed(q => { q.Limit = 2; q.Cursor = first.NextCursor; }), CancellationToken.None);

        Assert.Equal([a.Id, b.Id], Ids(first));
        Assert.Equal([d.Id], Ids(second));
    }

    [Theory]
    [InlineData("not-a-cursor")]
    [InlineData("AAAA")]
    [InlineData("!!!")]
    public async Task An_invalid_cursor_is_a_bad_request(string cursor)
    {
        var viewer = await NewUserAsync();

        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().GetFeedAsync(viewer.Id, Feed(q => q.Cursor = cursor), CancellationToken.None));
        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().GetMyPostsAsync(viewer.Id, Paging(cursor: cursor), CancellationToken.None));
        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().GetSavedPostsAsync(viewer.Id, Paging(cursor: cursor), CancellationToken.None));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(51)]
    public async Task A_limit_outside_1_to_50_is_a_bad_request(int limit)
    {
        var viewer = await NewUserAsync();

        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().GetFeedAsync(viewer.Id, Feed(q => q.Limit = limit), CancellationToken.None));
        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().GetMyPostsAsync(viewer.Id, Paging(limit), CancellationToken.None));
        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().GetSavedPostsAsync(viewer.Id, Paging(limit), CancellationToken.None));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    public async Task The_limit_boundaries_are_accepted(int limit)
    {
        var viewer = await NewUserAsync();

        var page = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Limit = limit), CancellationToken.None);

        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task A_cursor_from_the_far_past_or_future_is_valid_and_simply_matches_nothing_or_everything()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var post = await SeedAsync(author, minutesAgo: 3);

        var beforeEverything = new PageCursor(Ago(60 * 24 * 365), Guid.Empty).Encode();
        var afterEverything = new PageCursor(_time.Now.AddYears(1), Guid.Empty).Encode();

        var none = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Cursor = beforeEverything), CancellationToken.None);
        var all = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Cursor = afterEverything), CancellationToken.None);

        Assert.Empty(none.Items);
        Assert.Equal([post.Id], Ids(all));
    }

    // =====================================================================================
    // Feed: filters
    // =====================================================================================

    [Fact]
    public async Task The_feed_filters_by_type_and_by_species()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var lostDog = await SeedAsync(author, PostType.Lost, 5);
        var foundDog = await SeedAsync(author, PostType.Found, 4);
        var lostCat = await SeedAsync(author, PostType.Lost, 3, post => post.Species = AnimalSpecies.Cat);
        var foundUnknown = await SeedAsync(author, PostType.Found, 2, post => post.Species = AnimalSpecies.Unknown);

        var lost = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Type = PostType.Lost), CancellationToken.None);
        var found = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Type = PostType.Found), CancellationToken.None);
        var cats = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Species = AnimalSpecies.Cat), CancellationToken.None);
        var unknown = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Species = AnimalSpecies.Unknown), CancellationToken.None);
        var foundDogs = await Service().GetFeedAsync(viewer.Id,
            Feed(q => { q.Type = PostType.Found; q.Species = AnimalSpecies.Dog; }), CancellationToken.None);

        Assert.Equal([lostCat.Id, lostDog.Id], Ids(lost));
        Assert.Equal([foundUnknown.Id, foundDog.Id], Ids(found));
        Assert.Equal([lostCat.Id], Ids(cats));
        Assert.Equal([foundUnknown.Id], Ids(unknown));
        Assert.Equal([foundDog.Id], Ids(foundDogs));
    }

    [Fact]
    public async Task The_period_filter_is_a_rolling_window_on_the_incident_time()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var today = await SeedAsync(author, minutesAgo: 50, configure: post => post.IncidentAt = _time.Now.AddHours(-12));
        var thisWeek = await SeedAsync(author, minutesAgo: 40, configure: post => post.IncidentAt = _time.Now.AddDays(-3));
        var thisMonth = await SeedAsync(author, minutesAgo: 30, configure: post => post.IncidentAt = _time.Now.AddDays(-20));
        // Published a minute ago, but the animal was lost two months ago: the period is about the incident.
        var old = await SeedAsync(author, minutesAgo: 1, configure: post => post.IncidentAt = _time.Now.AddDays(-60));

        var day = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Period = DatePeriod.Today), CancellationToken.None);
        var week = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Period = DatePeriod.Last7Days), CancellationToken.None);
        var month = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Period = DatePeriod.Last30Days), CancellationToken.None);
        var any = await Service().GetFeedAsync(viewer.Id, Feed(), CancellationToken.None);

        Assert.Equal([today.Id], Ids(day));
        Assert.Equal([thisWeek.Id, today.Id], Ids(week));
        Assert.Equal([thisMonth.Id, thisWeek.Id, today.Id], Ids(month));
        Assert.Equal(4, any.Items.Count);
        Assert.Contains(old.Id, Ids(any));
    }

    [Fact]
    public async Task The_location_filter_matches_the_location_text_ignoring_case_and_treating_wildcards_literally()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var park = await SeedAsync(author, minutesAgo: 4, configure: post => post.LocationDescription = "Parcul Herăstrău, București");
        var cluj = await SeedAsync(author, minutesAgo: 3, configure: post => post.LocationDescription = "Cluj-Napoca");
        var discount = await SeedAsync(author, minutesAgo: 2, configure: post => post.LocationDescription = "Reduceri 50% azi_[x]");
        await SeedAsync(author, minutesAgo: 1, configure: post => post.LocationDescription = null);

        var byCity = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Location = "  CLUJ "), CancellationToken.None);
        var byPart = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Location = "herăstrău"), CancellationToken.None);
        var percent = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Location = "50%"), CancellationToken.None);
        var specials = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Location = "azi_[x]"), CancellationToken.None);
        var bareWildcard = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Location = "%"), CancellationToken.None);
        var underscore = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Location = "Cluj_Napoca"), CancellationToken.None);
        var blank = await Service().GetFeedAsync(viewer.Id, Feed(q => q.Location = "   "), CancellationToken.None);

        Assert.Equal([cluj.Id], Ids(byCity));
        Assert.Equal([park.Id], Ids(byPart));
        Assert.Equal([discount.Id], Ids(percent));
        Assert.Equal([discount.Id], Ids(specials));
        Assert.Equal([discount.Id], Ids(bareWildcard)); // only the one post that really contains a '%'
        Assert.Empty(underscore.Items); // '_' is not "any character"
        Assert.Equal(4, blank.Items.Count); // blank = no filter
    }

    [Fact]
    public async Task The_search_matches_name_breed_description_location_and_species()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var rex = await SeedAsync(author, minutesAgo: 5, configure: post =>
        {
            post.AnimalName = "Rex";
            post.Breed = "Labrador";
            post.Description = "Friendly, answers to his name near the playground";
            post.LocationDescription = "Parcul Tineretului";
        });
        var mia = await SeedAsync(author, PostType.Found, 4, post =>
        {
            post.Species = AnimalSpecies.Cat;
            post.Breed = "Siamese";
            post.Description = "Very scared";
            post.LocationDescription = "Cluj-Napoca";
        });
        var hidden = await SeedAsync(author, PostType.Found, 3, post =>
        {
            post.Species = AnimalSpecies.Other;
            post.IdentifyingDetails = "secret-marker"; // not a searched field
        });

        async Task<List<Guid>> Search(string text) =>
            Ids(await Service().GetFeedAsync(viewer.Id, Feed(q => q.Search = text), CancellationToken.None));

        Assert.Equal([rex.Id], await Search("rex")); // name, any case
        Assert.Equal([rex.Id], await Search("LABRA")); // breed, part of a word
        Assert.Equal([rex.Id], await Search("playground")); // description
        Assert.Equal([rex.Id], await Search("tineretului")); // location
        Assert.Equal([mia.Id], await Search("siamese"));
        Assert.Equal([mia.Id], await Search("cluj"));
        Assert.Equal([mia.Id], await Search("cat")); // species, by name
        Assert.Equal([rex.Id], await Search("dog")); // species of Rex (no other searched field contains "dog")
        Assert.Equal([hidden.Id], await Search("other"));
        Assert.Equal([rex.Id], await Search("  Rex  ")); // trimmed
        Assert.Empty(await Search("secret-marker"));
        Assert.Empty(await Search("%")); // a literal percent, not "everything"
        Assert.Empty(await Search("_"));
        Assert.Empty(await Search("[a-z]"));
        Assert.Equal(3, (await Search("   ")).Count); // blank = no filter
    }

    [Fact]
    public async Task Filters_combine_and_still_page()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var matching = new List<Post>();
        for (var minutes = 1; minutes <= 3; minutes++)
        {
            matching.Add(await SeedAsync(author, PostType.Found, minutes, post =>
            {
                post.Species = AnimalSpecies.Cat;
                post.LocationDescription = "Cluj-Napoca";
            }));
        }

        await SeedAsync(author, PostType.Found, 1, post => { post.Species = AnimalSpecies.Dog; post.LocationDescription = "Cluj"; });
        await SeedAsync(author, PostType.Lost, 1, post => { post.Species = AnimalSpecies.Cat; post.LocationDescription = "Cluj"; });
        await SeedAsync(author, PostType.Found, 1, post => { post.Species = AnimalSpecies.Cat; post.LocationDescription = "Iași"; });

        void Filters(PostFeedQueryDto q)
        {
            q.Type = PostType.Found;
            q.Species = AnimalSpecies.Cat;
            q.Location = "cluj";
            q.Period = DatePeriod.Last7Days;
            q.Limit = 2;
        }

        var first = await Service().GetFeedAsync(viewer.Id, Feed(Filters), CancellationToken.None);
        var second = await Service().GetFeedAsync(viewer.Id, Feed(q => { Filters(q); q.Cursor = first.NextCursor; }), CancellationToken.None);

        Assert.Equal(2, first.Items.Count);
        Assert.Single(second.Items);
        Assert.Equal(matching.Select(post => post.Id).ToHashSet(), Ids(first).Concat(Ids(second)).ToHashSet());
        Assert.Null(second.NextCursor);
    }

    [Fact]
    public async Task An_undefined_filter_value_is_a_bad_request()
    {
        var viewer = await NewUserAsync();

        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().GetFeedAsync(viewer.Id, Feed(q => q.Type = (PostType)99), CancellationToken.None));
        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().GetFeedAsync(viewer.Id, Feed(q => q.Species = (AnimalSpecies)99), CancellationToken.None));
        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().GetFeedAsync(viewer.Id, Feed(q => q.Period = (DatePeriod)99), CancellationToken.None));
        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().GetFeedAsync(viewer.Id, Feed(q => q.Search = new string('x', 101)), CancellationToken.None));
    }

    // =====================================================================================
    // Feed: what the summaries contain
    // =====================================================================================

    [Fact]
    public async Task Summaries_carry_the_author_the_main_photo_a_short_description_and_the_viewers_bookmark()
    {
        var author = await NewUserAsync("Ana");
        var viewer = await NewUserAsync();
        var saved = await SeedAsync(author, minutesAgo: 2, configure: post => post.Description = new string('d', 300));
        var notSaved = await SeedAsync(author, minutesAgo: 3, configure: post =>
        {
            post.Description = null;
            post.IdentifyingDetails = "Red collar";
        });

        await using (var db = database.NewContext())
        {
            // Inserted out of order on purpose: the main photo is the one with SortOrder 0, not the first row.
            db.PostImages.AddRange(
                new PostImage { PostId = saved.Id, BlobName = $"posts/{saved.Id:N}/1.jpg", ContentType = "image/jpeg", SortOrder = 1 },
                new PostImage { PostId = saved.Id, BlobName = $"posts/{saved.Id:N}/0.jpg", ContentType = "image/jpeg", SortOrder = 0 });
            await db.SaveChangesAsync();
        }

        await SeedBookmarkAsync(viewer, saved, Ago(1));

        var page = await Service().GetFeedAsync(viewer.Id, Feed(), CancellationToken.None);

        var first = page.Items[0];
        Assert.Equal(saved.Id, first.Id);
        Assert.True(first.IsSaved);
        Assert.Equal($"https://blobs.test/PostImages/posts/{saved.Id:N}/0.jpg", first.MainImageUrl);
        Assert.Equal(140, first.ShortDescription.Length);
        Assert.Equal(author.Id, first.Author.Id);
        Assert.Equal("Ana", first.Author.DisplayName);
        Assert.Equal(PostType.Lost, first.Type);
        Assert.Equal("Rex", first.AnimalName);

        var second = page.Items[1];
        Assert.Equal(notSaved.Id, second.Id);
        Assert.False(second.IsSaved);
        Assert.Null(second.MainImageUrl);
        Assert.Equal("Red collar", second.ShortDescription);
    }

    [Fact]
    public async Task Another_users_bookmarks_do_not_mark_posts_as_saved_for_the_viewer()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var other = await NewUserAsync();
        var post = await SeedAsync(author);
        await SeedBookmarkAsync(other, post, Ago(1));

        var forViewer = await Service().GetFeedAsync(viewer.Id, Feed(), CancellationToken.None);
        var forOther = await Service().GetFeedAsync(other.Id, Feed(), CancellationToken.None);

        Assert.False(forViewer.Items.Single().IsSaved);
        Assert.True(forOther.Items.Single().IsSaved);
    }

    [Fact]
    public async Task An_approximate_location_is_blurred_for_everyone_except_the_author()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var post = await SeedAsync(author, configure: p =>
        {
            p.IsLocationApproximate = true;
            p.Latitude = 44.426812345;
            p.Longitude = 26.102512345;
        });

        var seenByViewer = (await Service().GetFeedAsync(viewer.Id, Feed(), CancellationToken.None)).Items.Single();
        var seenByAuthor = (await Service().GetFeedAsync(author.Id, Feed(), CancellationToken.None)).Items.Single();
        var detailsForViewer = await Service().GetDetailsAsync(viewer.Id, post.Id, CancellationToken.None);

        Assert.True(seenByViewer.IsLocationApproximate);
        Assert.NotEqual(post.Latitude, seenByViewer.Latitude);
        Assert.NotEqual(post.Longitude, seenByViewer.Longitude);
        Assert.Equal(post.Latitude, seenByAuthor.Latitude);
        Assert.Equal(post.Longitude, seenByAuthor.Longitude);
        Assert.Equal(seenByViewer.Latitude, detailsForViewer.Latitude);
        Assert.Equal(seenByViewer.Longitude, detailsForViewer.Longitude);

        // The stored coordinates are untouched (matching needs them).
        var stored = await ReloadAsync(post.Id);
        Assert.Equal(44.426812345, stored.Latitude);
    }

    [Fact]
    public async Task Posts_of_a_deleted_user_stay_in_the_feed_marked_as_deleted()
    {
        var gone = await NewUserAsync(deleted: true);
        var viewer = await NewUserAsync();
        await SeedAsync(gone);

        var item = (await Service().GetFeedAsync(viewer.Id, Feed(), CancellationToken.None)).Items.Single();

        Assert.True(item.Author.IsDeleted);
        Assert.Equal("Deleted user", item.Author.DisplayName);
    }

    [Fact]
    public async Task A_feed_page_costs_two_queries_however_many_posts_it_has()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        for (var index = 1; index <= 8; index++)
        {
            var post = await SeedAsync(author, minutesAgo: index);
            await using var db = database.NewContext();
            db.PostImages.AddRange(
                new PostImage { PostId = post.Id, BlobName = $"posts/{post.Id:N}/0.jpg", ContentType = "image/jpeg", SortOrder = 0 },
                new PostImage { PostId = post.Id, BlobName = $"posts/{post.Id:N}/1.jpg", ContentType = "image/jpeg", SortOrder = 1 });
            await db.SaveChangesAsync();
        }

        var counter = new QueryCounter();
        var page = await Service(counter).GetFeedAsync(viewer.Id, Feed(), CancellationToken.None);

        Assert.Equal(8, page.Items.Count);
        Assert.All(page.Items, item => Assert.NotNull(item.MainImageUrl));
        Assert.Equal(2, counter.Count); // posts (+ authors + main photos), then the viewer's bookmarks among them
    }

    [Fact]
    public async Task The_feed_does_not_track_entities()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        await SeedAsync(author);
        await using var db = database.NewContext();
        var service = new PostService(
            db, new PostMapper(_blobs, Options.Create(new StorageOptions())), _time, NullLogger<PostService>.Instance);

        await service.GetFeedAsync(viewer.Id, Feed(), CancellationToken.None);
        await service.GetMyPostsAsync(viewer.Id, Paging(), CancellationToken.None);
        await service.GetSavedPostsAsync(viewer.Id, Paging(), CancellationToken.None);
        var post = await db.Posts.AsNoTracking().FirstAsync();
        await service.GetDetailsAsync(viewer.Id, post.Id, CancellationToken.None);

        Assert.Empty(db.ChangeTracker.Entries());
    }

    // =====================================================================================
    // Details
    // =====================================================================================

    [Fact]
    public async Task Details_of_an_active_post_include_everything_the_dto_needs()
    {
        var author = await NewUserAsync("Ana");
        var viewer = await NewUserAsync();
        var commenter = await NewUserAsync();
        var post = await SeedAsync(author, configure: p =>
        {
            p.Breed = "Labrador";
            p.IdentifyingDetails = "Red collar, microchip";
            p.Description = "Escaped from the yard";
            p.LocationDescription = "Parcul Tineretului";
        });

        await using (var db = database.NewContext())
        {
            db.PostImages.AddRange(
                new PostImage { PostId = post.Id, BlobName = "b/1.png", ContentType = "image/png", SortOrder = 1 },
                new PostImage { PostId = post.Id, BlobName = "b/0.jpg", ContentType = "image/jpeg", SortOrder = 0 });
            db.Comments.AddRange(
                new Comment { PostId = post.Id, AuthorId = commenter.Id, Text = "Seen him!" },
                new Comment { PostId = post.Id, AuthorId = author.Id, Text = "Where?" });
            await db.SaveChangesAsync();
        }

        await SeedBookmarkAsync(viewer, post, Ago(1));

        var details = await Service().GetDetailsAsync(viewer.Id, post.Id, CancellationToken.None);

        Assert.Equal(post.Id, details.Id);
        Assert.Equal(PostStatus.Active, details.Status);
        Assert.Equal("Rex", details.AnimalName);
        Assert.Equal("Labrador", details.Breed);
        Assert.Equal("Red collar, microchip", details.IdentifyingDetails);
        Assert.Equal("Escaped from the yard", details.Description);
        Assert.Equal("Parcul Tineretului", details.LocationDescription);
        Assert.Equal("Ana", details.Author.DisplayName);
        Assert.Equal(2, details.CommentCount);
        Assert.False(details.IsOwner);
        Assert.True(details.IsSaved);
        Assert.Null(details.ResolvedAt);
        Assert.Equal(["https://blobs.test/PostImages/b/0.jpg", "https://blobs.test/PostImages/b/1.png"], details.Images.Select(image => image.Url));
        Assert.Equal([0, 1], details.Images.Select(image => image.SortOrder));
        Assert.Equal(details.Images[0].Url, details.MainImageUrl);
    }

    [Fact]
    public async Task The_author_sees_is_owner()
    {
        var author = await NewUserAsync();
        var post = await SeedAsync(author);

        var details = await Service().GetDetailsAsync(author.Id, post.Id, CancellationToken.None);

        Assert.True(details.IsOwner);
        Assert.False(details.IsSaved);
        Assert.Equal(0, details.CommentCount);
        Assert.Empty(details.Images);
    }

    [Fact]
    public async Task A_resolved_post_is_still_readable_by_anyone()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var resolvedAt = Ago(2);
        var post = await SeedAsync(author, configure: p => Resolved(p, resolvedAt));

        var details = await Service().GetDetailsAsync(viewer.Id, post.Id, CancellationToken.None);

        Assert.Equal(PostStatus.Resolved, details.Status);
        Assert.Equal(resolvedAt, details.ResolvedAt);
    }

    [Fact]
    public async Task Details_of_a_missing_post_are_not_found()
    {
        var viewer = await NewUserAsync();

        var failure = await Assert.ThrowsAsync<NotFoundException>(() =>
            Service().GetDetailsAsync(viewer.Id, Guid.NewGuid(), CancellationToken.None));

        Assert.Equal("The post was not found.", failure.Message);
    }

    [Fact]
    public async Task Details_cost_a_fixed_number_of_queries()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var post = await SeedAsync(author);
        await using (var db = database.NewContext())
        {
            for (var order = 0; order < 4; order++)
            {
                db.PostImages.Add(new PostImage { PostId = post.Id, BlobName = $"b/{order}.jpg", ContentType = "image/jpeg", SortOrder = order });
            }

            await db.SaveChangesAsync();
        }

        var counter = new QueryCounter();
        var details = await Service(counter).GetDetailsAsync(viewer.Id, post.Id, CancellationToken.None);

        Assert.Equal(4, details.Images.Count);
        Assert.Equal(3, counter.Count); // post + author + photos, the comment count, the bookmark
    }

    // =====================================================================================
    // My posts
    // =====================================================================================

    [Fact]
    public async Task My_posts_are_only_mine_active_and_resolved_newest_first()
    {
        var me = await NewUserAsync();
        var other = await NewUserAsync();
        var oldest = await SeedAsync(me, minutesAgo: 30);
        var resolved = await SeedAsync(me, PostType.Found, 20, post => Resolved(post, Ago(10)));
        var newest = await SeedAsync(me, minutesAgo: 1);
        await SeedAsync(other, minutesAgo: 5);

        var page = await Service().GetMyPostsAsync(me.Id, Paging(), CancellationToken.None);

        Assert.Equal([newest.Id, resolved.Id, oldest.Id], Ids(page));
        Assert.All(page.Items, item => Assert.Equal(me.Id, item.Author.Id));
        Assert.Equal(PostStatus.Resolved, page.Items[1].Status);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task My_posts_page_with_a_cursor()
    {
        var me = await NewUserAsync();
        var posts = new List<Post>();
        for (var minutes = 1; minutes <= 5; minutes++)
        {
            posts.Add(await SeedAsync(me, minutesAgo: minutes));
        }

        var first = await Service().GetMyPostsAsync(me.Id, Paging(3), CancellationToken.None);
        var second = await Service().GetMyPostsAsync(me.Id, Paging(3, first.NextCursor), CancellationToken.None);

        Assert.Equal(posts.Take(3).Select(post => post.Id), Ids(first));
        Assert.Equal(posts.Skip(3).Select(post => post.Id), Ids(second));
        Assert.Null(second.NextCursor);
    }

    [Fact]
    public async Task No_posts_of_my_own_is_an_empty_page()
    {
        var me = await NewUserAsync();
        var other = await NewUserAsync();
        await SeedAsync(other);

        var page = await Service().GetMyPostsAsync(me.Id, Paging(), CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.Null(page.NextCursor);
    }

    // =====================================================================================
    // Saved posts (the list)
    // =====================================================================================

    [Fact]
    public async Task The_saved_list_is_newest_saved_first_and_includes_resolved_posts()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var other = await NewUserAsync();
        var first = await SeedAsync(author, minutesAgo: 50);
        var second = await SeedAsync(author, minutesAgo: 1, configure: post => Resolved(post, Ago(0)));
        var third = await SeedAsync(author, minutesAgo: 25);
        var notMine = await SeedAsync(author, minutesAgo: 5);

        await SeedBookmarkAsync(me, first, Ago(30));
        await SeedBookmarkAsync(me, second, Ago(20)); // saved later than `first`, although published earlier than it
        await SeedBookmarkAsync(me, third, Ago(10));
        await SeedBookmarkAsync(other, notMine, Ago(1));

        var page = await Service().GetSavedPostsAsync(me.Id, Paging(), CancellationToken.None);

        Assert.Equal([third.Id, second.Id, first.Id], Ids(page));
        Assert.All(page.Items, item => Assert.True(item.IsSaved));
        Assert.Equal(PostStatus.Resolved, page.Items[1].Status);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task The_saved_list_pages_on_the_time_of_saving_with_ties_broken_by_post_id()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var saved = new List<Post>();
        var sameInstant = Ago(5);
        for (var index = 0; index < 5; index++)
        {
            var post = await SeedAsync(author, minutesAgo: 100 + index);
            await SeedBookmarkAsync(me, post, sameInstant); // all saved at the very same instant
            saved.Add(post);
        }

        var everything = Ids(await Service().GetSavedPostsAsync(me.Id, Paging(50), CancellationToken.None));
        var paged = new List<Guid>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await Service().GetSavedPostsAsync(me.Id, Paging(2, cursor), CancellationToken.None);
            paged.AddRange(Ids(page));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor is not null && pages < 10);

        Assert.Equal(saved.Select(post => post.Id).ToHashSet(), everything.ToHashSet());
        Assert.Equal(3, pages);
        Assert.Equal(everything, paged);
    }

    [Fact]
    public async Task A_bookmark_removed_between_pages_just_disappears()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var a = await SeedAsync(author, minutesAgo: 90);
        var b = await SeedAsync(author, minutesAgo: 80);
        var c = await SeedAsync(author, minutesAgo: 70);
        await SeedBookmarkAsync(me, a, Ago(30));
        await SeedBookmarkAsync(me, b, Ago(20));
        await SeedBookmarkAsync(me, c, Ago(10));

        var first = await Service().GetSavedPostsAsync(me.Id, Paging(1), CancellationToken.None);
        await Service().UnsaveAsync(me.Id, b.Id, CancellationToken.None);
        var second = await Service().GetSavedPostsAsync(me.Id, Paging(1, first.NextCursor), CancellationToken.None);

        Assert.Equal([c.Id], Ids(first));
        Assert.Equal([a.Id], Ids(second));
        Assert.Null(second.NextCursor);
    }

    [Fact]
    public async Task The_saved_list_costs_one_query()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        for (var index = 1; index <= 5; index++)
        {
            await SeedBookmarkAsync(me, await SeedAsync(author, minutesAgo: 100 + index), Ago(index));
        }

        var counter = new QueryCounter();
        var page = await Service(counter).GetSavedPostsAsync(me.Id, Paging(), CancellationToken.None);

        Assert.Equal(5, page.Items.Count);
        Assert.Equal(1, counter.Count);
    }

    // =====================================================================================
    // Save / unsave
    // =====================================================================================

    [Fact]
    public async Task Saving_a_post_creates_one_bookmark_for_the_caller_and_changes_nothing_else()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var post = await SeedAsync(author);

        await Service().SaveAsync(me.Id, post.Id, CancellationToken.None);

        var bookmark = await Read().SavedPosts.AsNoTracking().SingleAsync();
        Assert.Equal(me.Id, bookmark.UserId);
        Assert.Equal(post.Id, bookmark.PostId);
        Assert.Equal(_time.Now, bookmark.SavedAt);

        var after = await ReloadAsync(post.Id);
        Assert.Equal(PostStatus.Active, after.Status);
        Assert.Equal(post.UpdatedAt, after.UpdatedAt);

        var details = await Service().GetDetailsAsync(me.Id, post.Id, CancellationToken.None);
        Assert.True(details.IsSaved);
    }

    [Fact]
    public async Task Saving_twice_is_a_no_op_that_keeps_the_first_bookmark()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var post = await SeedAsync(author);
        var firstMoment = _time.Now;

        await Service().SaveAsync(me.Id, post.Id, CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(5));
        await Service().SaveAsync(me.Id, post.Id, CancellationToken.None);

        var bookmark = await Read().SavedPosts.AsNoTracking().SingleAsync();
        Assert.Equal(firstMoment, bookmark.SavedAt);
    }

    [Fact]
    public async Task Two_users_can_save_the_same_post_independently()
    {
        var author = await NewUserAsync();
        var first = await NewUserAsync();
        var second = await NewUserAsync();
        var post = await SeedAsync(author);

        await Service().SaveAsync(first.Id, post.Id, CancellationToken.None);
        await Service().SaveAsync(second.Id, post.Id, CancellationToken.None);

        Assert.Equal(2, await Read().SavedPosts.CountAsync());
        await Service().UnsaveAsync(first.Id, post.Id, CancellationToken.None);
        var left = await Read().SavedPosts.AsNoTracking().SingleAsync();
        Assert.Equal(second.Id, left.UserId); // unsaving only ever touches the caller's own bookmark
    }

    [Fact]
    public async Task Concurrent_saves_of_the_same_post_leave_one_bookmark_and_no_error()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var post = await SeedAsync(author);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Service().SaveAsync(me.Id, post.Id, CancellationToken.None)));

        Assert.Equal(1, await Read().SavedPosts.CountAsync());
    }

    [Fact]
    public async Task A_duplicate_bookmark_inserted_in_the_middle_of_a_save_is_handled_as_already_saved()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var post = await SeedAsync(author);

        // After this service has checked that nothing is saved yet, a competing request commits the same bookmark.
        var competing = new BeforeFirstSave(() => SeedBookmarkAsync(me, post, Ago(1)));

        await Service(competing).SaveAsync(me.Id, post.Id, CancellationToken.None); // must not throw

        Assert.Equal(1, await Read().SavedPosts.CountAsync());
    }

    [Fact]
    public async Task Saving_a_missing_post_is_not_found_and_saves_nothing()
    {
        var me = await NewUserAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => Service().SaveAsync(me.Id, Guid.NewGuid(), CancellationToken.None));

        Assert.Equal(0, await Read().SavedPosts.CountAsync());
    }

    [Fact]
    public async Task A_resolved_post_can_be_saved_and_unsaved()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var post = await SeedAsync(author, configure: p => Resolved(p, Ago(1)));

        await Service().SaveAsync(me.Id, post.Id, CancellationToken.None);
        Assert.Equal(1, await Read().SavedPosts.CountAsync());

        await Service().UnsaveAsync(me.Id, post.Id, CancellationToken.None);
        Assert.Equal(0, await Read().SavedPosts.CountAsync());
    }

    [Fact]
    public async Task Unsaving_removes_the_bookmark_but_never_the_post()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var post = await SeedAsync(author);
        await Service().SaveAsync(me.Id, post.Id, CancellationToken.None);

        await Service().UnsaveAsync(me.Id, post.Id, CancellationToken.None);

        Assert.Equal(0, await Read().SavedPosts.CountAsync());
        Assert.Equal(1, await Read().Posts.CountAsync(candidate => candidate.Id == post.Id));
        Assert.False((await Service().GetDetailsAsync(me.Id, post.Id, CancellationToken.None)).IsSaved);
    }

    [Fact]
    public async Task Unsaving_a_post_that_was_not_saved_is_a_no_op()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var post = await SeedAsync(author);

        await Service().UnsaveAsync(me.Id, post.Id, CancellationToken.None);
        await Service().UnsaveAsync(me.Id, post.Id, CancellationToken.None);

        Assert.Equal(0, await Read().SavedPosts.CountAsync());
    }

    [Fact]
    public async Task Another_user_cannot_remove_my_bookmark()
    {
        var author = await NewUserAsync();
        var me = await NewUserAsync();
        var stranger = await NewUserAsync();
        var post = await SeedAsync(author);
        await Service().SaveAsync(me.Id, post.Id, CancellationToken.None);

        await Service().UnsaveAsync(stranger.Id, post.Id, CancellationToken.None);

        var bookmark = await Read().SavedPosts.AsNoTracking().SingleAsync();
        Assert.Equal(me.Id, bookmark.UserId);
    }

    [Fact]
    public async Task Unsaving_a_missing_post_is_not_found()
    {
        var me = await NewUserAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => Service().UnsaveAsync(me.Id, Guid.NewGuid(), CancellationToken.None));
    }

    // =====================================================================================
    // Resolve
    // =====================================================================================

    [Fact]
    public async Task The_author_resolves_a_post_and_it_leaves_the_feed_but_not_the_database()
    {
        var author = await NewUserAsync();
        var viewer = await NewUserAsync();
        var post = await SeedAsync(author, minutesAgo: 30);
        var untouched = await SeedAsync(author, minutesAgo: 20);
        _time.Advance(TimeSpan.FromMinutes(1));

        await Service().ResolveAsync(author.Id, post.Id, CancellationToken.None);

        var stored = await ReloadAsync(post.Id);
        Assert.Equal(PostStatus.Resolved, stored.Status);
        Assert.Equal(_time.Now, stored.ResolvedAt);
        Assert.Equal(_time.Now, stored.UpdatedAt);
        Assert.Equal(post.CreatedAt, stored.CreatedAt);
        Assert.Equal(post.AuthorId, stored.AuthorId);

        Assert.Equal([untouched.Id], Ids(await Service().GetFeedAsync(viewer.Id, Feed(), CancellationToken.None)));
        var mine = await Service().GetMyPostsAsync(author.Id, Paging(), CancellationToken.None);
        Assert.Contains(mine.Items, item => item.Id == post.Id && item.Status == PostStatus.Resolved);
        var details = await Service().GetDetailsAsync(viewer.Id, post.Id, CancellationToken.None);
        Assert.Equal(PostStatus.Resolved, details.Status);
        Assert.Equal(_time.Now, details.ResolvedAt);

        Assert.Equal(PostStatus.Active, (await ReloadAsync(untouched.Id)).Status);
    }

    [Fact]
    public async Task Resolving_keeps_the_bookmarks_comments_and_photos_of_the_post()
    {
        var author = await NewUserAsync();
        var fan = await NewUserAsync();
        var post = await SeedAsync(author);
        await using (var db = database.NewContext())
        {
            db.PostImages.Add(new PostImage { PostId = post.Id, BlobName = "b/0.jpg", ContentType = "image/jpeg", SortOrder = 0 });
            db.Comments.Add(new Comment { PostId = post.Id, AuthorId = fan.Id, Text = "Good luck!" });
            await db.SaveChangesAsync();
        }

        await Service().SaveAsync(fan.Id, post.Id, CancellationToken.None);

        await Service().ResolveAsync(author.Id, post.Id, CancellationToken.None);

        var db2 = Read();
        Assert.Equal(1, await db2.PostImages.CountAsync(image => image.PostId == post.Id));
        Assert.Equal(1, await db2.Comments.CountAsync(comment => comment.PostId == post.Id));
        Assert.Equal(1, await db2.SavedPosts.CountAsync(saved => saved.PostId == post.Id));
    }

    [Fact]
    public async Task Resolving_someone_elses_post_is_forbidden_and_changes_nothing()
    {
        var author = await NewUserAsync();
        var stranger = await NewUserAsync();
        var post = await SeedAsync(author);

        await Assert.ThrowsAsync<ForbiddenException>(() => Service().ResolveAsync(stranger.Id, post.Id, CancellationToken.None));

        var stored = await ReloadAsync(post.Id);
        Assert.Equal(PostStatus.Active, stored.Status);
        Assert.Null(stored.ResolvedAt);
        Assert.Equal(post.UpdatedAt, stored.UpdatedAt);
    }

    [Fact]
    public async Task Resolving_someone_elses_already_resolved_post_is_still_forbidden()
    {
        var author = await NewUserAsync();
        var stranger = await NewUserAsync();
        var post = await SeedAsync(author, configure: p => Resolved(p, Ago(1)));

        await Assert.ThrowsAsync<ForbiddenException>(() => Service().ResolveAsync(stranger.Id, post.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Resolving_a_missing_post_is_not_found()
    {
        var me = await NewUserAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => Service().ResolveAsync(me.Id, Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task Resolving_an_already_resolved_post_is_a_no_op_that_keeps_the_original_time()
    {
        var author = await NewUserAsync();
        var post = await SeedAsync(author);
        await Service().ResolveAsync(author.Id, post.Id, CancellationToken.None);
        var afterFirst = await ReloadAsync(post.Id);

        _time.Advance(TimeSpan.FromHours(2));
        await Service().ResolveAsync(author.Id, post.Id, CancellationToken.None);

        var afterSecond = await ReloadAsync(post.Id);
        Assert.Equal(PostStatus.Resolved, afterSecond.Status);
        Assert.Equal(afterFirst.ResolvedAt, afterSecond.ResolvedAt);
        Assert.Equal(afterFirst.UpdatedAt, afterSecond.UpdatedAt);
    }

    [Fact]
    public async Task Concurrent_resolves_all_succeed_and_the_post_keeps_one_resolved_time()
    {
        var author = await NewUserAsync();
        var post = await SeedAsync(author);

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Service().ResolveAsync(author.Id, post.Id, CancellationToken.None)));

        var stored = await ReloadAsync(post.Id);
        Assert.Equal(PostStatus.Resolved, stored.Status);
        Assert.Equal(_time.Now, stored.ResolvedAt);
    }

    // =====================================================================================
    // Update (edit)
    // =====================================================================================

    [Fact]
    public async Task The_author_edits_a_post_and_gets_the_new_details_back()
    {
        var author = await NewUserAsync("Ana");
        var post = await SeedAsync(author, configure: p => p.Description = "Old");
        _time.Advance(TimeSpan.FromMinutes(3));
        var newIncident = _time.Now.AddHours(-5);

        var details = await Service().UpdateAsync(author.Id, post.Id, Edit(post, request =>
        {
            request.Species = AnimalSpecies.Cat;
            request.AnimalName = "  Mia  ";
            request.Breed = " Siamese ";
            request.IdentifyingDetails = "Blue eyes";
            request.Description = "New text";
            request.Latitude = 46.77;
            request.Longitude = 23.59;
            request.LocationDescription = "Cluj-Napoca";
            request.IncidentAt = newIncident.ToOffset(TimeSpan.FromHours(2));
            request.IsLocationApproximate = true;
        }), CancellationToken.None);

        var stored = await ReloadAsync(post.Id);
        Assert.Equal(AnimalSpecies.Cat, stored.Species);
        Assert.Equal("Mia", stored.AnimalName);
        Assert.Equal("Siamese", stored.Breed);
        Assert.Equal("Blue eyes", stored.IdentifyingDetails);
        Assert.Equal("New text", stored.Description);
        Assert.Equal(46.77, stored.Latitude);
        Assert.Equal(23.59, stored.Longitude);
        Assert.Equal("Cluj-Napoca", stored.LocationDescription);
        Assert.Equal(newIncident, stored.IncidentAt);
        Assert.True(stored.IsLocationApproximate);
        Assert.Equal(_time.Now, stored.UpdatedAt);

        // What can't be edited stays.
        Assert.Equal(post.Type, stored.Type);
        Assert.Equal(PostStatus.Active, stored.Status);
        Assert.Equal(post.CreatedAt, stored.CreatedAt);
        Assert.Equal(post.AuthorId, stored.AuthorId);

        Assert.Equal(post.Id, details.Id);
        Assert.True(details.IsOwner);
        Assert.Equal("New text", details.Description);
        Assert.Equal("Mia", details.AnimalName);
        Assert.Equal(46.77, details.Latitude); // the author sees the exact pin
        Assert.Equal(_time.Now, details.UpdatedAt);
    }

    [Fact]
    public async Task Blank_optional_text_is_stored_as_null()
    {
        var author = await NewUserAsync();
        var post = await SeedAsync(author, configure: p =>
        {
            p.Breed = "Old";
            p.Description = "Old";
            p.IdentifyingDetails = "Old";
            p.LocationDescription = "Old";
        });

        await Service().UpdateAsync(author.Id, post.Id, Edit(post, request =>
        {
            request.Breed = "   ";
            request.Description = "";
            request.IdentifyingDetails = null;
            request.LocationDescription = "\t";
        }), CancellationToken.None);

        var stored = await ReloadAsync(post.Id);
        Assert.Null(stored.Breed);
        Assert.Null(stored.Description);
        Assert.Null(stored.IdentifyingDetails);
        Assert.Null(stored.LocationDescription);
    }

    [Fact]
    public async Task Editing_a_post_that_is_not_mine_is_forbidden_and_changes_nothing()
    {
        var author = await NewUserAsync();
        var stranger = await NewUserAsync();
        var post = await SeedAsync(author, configure: p => p.Description = "Mine");

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service().UpdateAsync(stranger.Id, post.Id, Edit(post, request => request.Description = "Hijacked"), CancellationToken.None));

        Assert.Equal("Mine", (await ReloadAsync(post.Id)).Description);
    }

    [Fact]
    public async Task Ownership_is_checked_before_the_content_so_a_stranger_gets_forbidden_even_for_a_bad_form()
    {
        var author = await NewUserAsync();
        var stranger = await NewUserAsync();
        var post = await SeedAsync(author);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service().UpdateAsync(stranger.Id, post.Id, Edit(post, request => request.Latitude = 500), CancellationToken.None));
    }

    [Fact]
    public async Task Editing_a_missing_post_is_not_found()
    {
        var me = await NewUserAsync();
        var template = new Post { Species = AnimalSpecies.Dog, Latitude = Lat, Longitude = Lon, IncidentAt = Ago(60) };

        await Assert.ThrowsAsync<NotFoundException>(() =>
            Service().UpdateAsync(me.Id, Guid.NewGuid(), Edit(template), CancellationToken.None));
    }

    [Fact]
    public async Task A_resolved_post_can_still_be_edited_and_stays_resolved()
    {
        var author = await NewUserAsync();
        var resolvedAt = Ago(5);
        var post = await SeedAsync(author, configure: p => Resolved(p, resolvedAt));

        await Service().UpdateAsync(author.Id, post.Id, Edit(post, request => request.Description = "Found him, thanks"), CancellationToken.None);

        var stored = await ReloadAsync(post.Id);
        Assert.Equal("Found him, thanks", stored.Description);
        Assert.Equal(PostStatus.Resolved, stored.Status);
        Assert.Equal(resolvedAt, stored.ResolvedAt);
    }

    [Fact]
    public async Task A_found_post_cannot_get_a_name_and_a_blank_name_stays_null()
    {
        var author = await NewUserAsync();
        var post = await SeedAsync(author, PostType.Found);

        var failure = await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().UpdateAsync(author.Id, post.Id, Edit(post, request => request.AnimalName = "Rex"), CancellationToken.None));
        Assert.Contains("can't have a name", failure.Message);
        Assert.Null((await ReloadAsync(post.Id)).AnimalName);

        await Service().UpdateAsync(author.Id, post.Id, Edit(post, request => request.AnimalName = "  "), CancellationToken.None);
        Assert.Null((await ReloadAsync(post.Id)).AnimalName);
    }

    [Fact]
    public async Task A_lost_post_needs_a_known_species_but_a_found_post_may_have_an_unknown_one()
    {
        var author = await NewUserAsync();
        var lost = await SeedAsync(author, PostType.Lost);
        var found = await SeedAsync(author, PostType.Found);

        var failure = await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().UpdateAsync(author.Id, lost.Id, Edit(lost, request => request.Species = AnimalSpecies.Unknown), CancellationToken.None));
        Assert.Contains("species", failure.Message);
        Assert.Equal(AnimalSpecies.Dog, (await ReloadAsync(lost.Id)).Species);

        await Service().UpdateAsync(author.Id, found.Id, Edit(found, request => request.Species = AnimalSpecies.Unknown), CancellationToken.None);
        Assert.Equal(AnimalSpecies.Unknown, (await ReloadAsync(found.Id)).Species);
    }

    [Fact]
    public async Task An_incident_in_the_future_is_rejected_but_the_clock_tolerance_is_honoured()
    {
        var author = await NewUserAsync();
        var post = await SeedAsync(author);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().UpdateAsync(author.Id, post.Id, Edit(post, request => request.IncidentAt = _time.Now.AddHours(1)), CancellationToken.None));

        await Service().UpdateAsync(author.Id, post.Id,
            Edit(post, request => request.IncidentAt = _time.Now.AddMinutes(1)), CancellationToken.None); // within the 2 minute tolerance
    }

    [Theory]
    [InlineData(91, 0)]
    [InlineData(-91, 0)]
    [InlineData(0, 181)]
    [InlineData(0, -181)]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public async Task Invalid_coordinates_are_rejected(double latitude, double longitude)
    {
        var author = await NewUserAsync();
        var post = await SeedAsync(author);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().UpdateAsync(author.Id, post.Id, Edit(post, request => { request.Latitude = latitude; request.Longitude = longitude; }), CancellationToken.None));

        Assert.Equal(Lat, (await ReloadAsync(post.Id)).Latitude);
    }

    [Fact]
    public async Task Missing_required_members_and_too_long_text_are_rejected()
    {
        var author = await NewUserAsync();
        var post = await SeedAsync(author);

        async Task Rejects(Action<UpdatePostRequestDto> change) =>
            await Assert.ThrowsAsync<BadRequestException>(() =>
                Service().UpdateAsync(author.Id, post.Id, Edit(post, change), CancellationToken.None));

        await Rejects(request => request.Species = null);
        await Rejects(request => request.Species = (AnimalSpecies)99);
        await Rejects(request => request.Latitude = null);
        await Rejects(request => request.Longitude = null);
        await Rejects(request => request.IncidentAt = null);
        await Rejects(request => request.AnimalName = new string('n', 61));
        await Rejects(request => request.Breed = new string('b', 61));
        await Rejects(request => request.Description = new string('d', 1501));
        await Rejects(request => request.IdentifyingDetails = new string('i', 1501));
        await Rejects(request => request.LocationDescription = new string('l', 201));
    }

    // =====================================================================================
    // Report
    // =====================================================================================

    [Fact]
    public async Task Reporting_a_post_stores_one_report_for_the_authenticated_user()
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var post = await SeedAsync(author);

        await Service().ReportAsync(reporter.Id, post.Id, Report(ReportReason.IncorrectInformation, "  The phone number is wrong  "), CancellationToken.None);

        var report = await Read().PostReports.AsNoTracking().SingleAsync();
        Assert.Equal(post.Id, report.PostId);
        Assert.Equal(reporter.Id, report.ReporterId);
        Assert.Equal(ReportReason.IncorrectInformation, report.Reason);
        Assert.Equal("The phone number is wrong", report.Details);
        Assert.Equal(_time.Now, report.CreatedAt);

        // Nothing about the post changes, and nothing of the report is visible to anybody through a DTO.
        var stored = await ReloadAsync(post.Id);
        Assert.Equal(PostStatus.Active, stored.Status);
        Assert.Equal(post.UpdatedAt, stored.UpdatedAt);
        Assert.Equal([post.Id], Ids(await Service().GetFeedAsync(reporter.Id, Feed(), CancellationToken.None)));
    }

    [Theory]
    [InlineData(ReportReason.IncorrectInformation)]
    [InlineData(ReportReason.Spam)]
    [InlineData(ReportReason.InappropriateContent)]
    public async Task Details_are_optional_for_the_ordinary_reasons(ReportReason reason)
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var post = await SeedAsync(author);

        await Service().ReportAsync(reporter.Id, post.Id, Report(reason, null), CancellationToken.None);

        var report = await Read().PostReports.AsNoTracking().SingleAsync();
        Assert.Equal(reason, report.Reason);
        Assert.Null(report.Details);
    }

    [Fact]
    public async Task Whitespace_only_details_are_stored_as_null_for_an_ordinary_reason()
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var post = await SeedAsync(author);

        await Service().ReportAsync(reporter.Id, post.Id, Report(ReportReason.Spam, "    "), CancellationToken.None);

        Assert.Null((await Read().PostReports.AsNoTracking().SingleAsync()).Details);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task The_other_reason_requires_details(string? details)
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var post = await SeedAsync(author);

        var failure = await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().ReportAsync(reporter.Id, post.Id, Report(ReportReason.Other, details), CancellationToken.None));

        Assert.Contains("describe", failure.Message);
        Assert.Equal(0, await Read().PostReports.CountAsync());
    }

    [Fact]
    public async Task The_other_reason_with_details_is_accepted()
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var post = await SeedAsync(author);

        await Service().ReportAsync(reporter.Id, post.Id, Report(ReportReason.Other, "Looks like a scam"), CancellationToken.None);

        var report = await Read().PostReports.AsNoTracking().SingleAsync();
        Assert.Equal(ReportReason.Other, report.Reason);
        Assert.Equal("Looks like a scam", report.Details);
    }

    [Fact]
    public async Task Details_of_exactly_500_characters_are_accepted_and_501_are_not()
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var other = await NewUserAsync();
        var post = await SeedAsync(author);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().ReportAsync(reporter.Id, post.Id, Report(ReportReason.Other, new string('x', 501)), CancellationToken.None));
        await Service().ReportAsync(other.Id, post.Id, Report(ReportReason.Other, new string('x', 500)), CancellationToken.None);

        Assert.Equal(1, await Read().PostReports.CountAsync());
    }

    [Fact]
    public async Task A_missing_or_unknown_reason_is_a_bad_request()
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var post = await SeedAsync(author);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().ReportAsync(reporter.Id, post.Id, Report(null), CancellationToken.None));
        await Assert.ThrowsAsync<BadRequestException>(() =>
            Service().ReportAsync(reporter.Id, post.Id, Report((ReportReason)99, "x"), CancellationToken.None));

        Assert.Equal(0, await Read().PostReports.CountAsync());
    }

    [Fact]
    public async Task Reporting_your_own_post_is_forbidden()
    {
        var author = await NewUserAsync();
        var post = await SeedAsync(author);

        var failure = await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service().ReportAsync(author.Id, post.Id, Report(), CancellationToken.None));

        Assert.Contains("your own", failure.Message);
        Assert.Equal(0, await Read().PostReports.CountAsync());
    }

    [Fact]
    public async Task Reporting_a_missing_post_is_not_found()
    {
        var reporter = await NewUserAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            Service().ReportAsync(reporter.Id, Guid.NewGuid(), Report(), CancellationToken.None));
    }

    [Fact]
    public async Task Reporting_the_same_post_twice_is_a_no_op_and_the_first_report_stands()
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var post = await SeedAsync(author);
        var firstMoment = _time.Now;

        await Service().ReportAsync(reporter.Id, post.Id, Report(ReportReason.Spam), CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(10));
        await Service().ReportAsync(reporter.Id, post.Id, Report(ReportReason.Other, "Changed my mind"), CancellationToken.None);

        var report = await Read().PostReports.AsNoTracking().SingleAsync();
        Assert.Equal(ReportReason.Spam, report.Reason);
        Assert.Null(report.Details);
        Assert.Equal(firstMoment, report.CreatedAt);
    }

    [Fact]
    public async Task Different_users_can_each_report_the_same_post_and_one_user_can_report_different_posts()
    {
        var author = await NewUserAsync();
        var first = await NewUserAsync();
        var second = await NewUserAsync();
        var postA = await SeedAsync(author, minutesAgo: 5);
        var postB = await SeedAsync(author, minutesAgo: 4);

        await Service().ReportAsync(first.Id, postA.Id, Report(), CancellationToken.None);
        await Service().ReportAsync(second.Id, postA.Id, Report(), CancellationToken.None);
        await Service().ReportAsync(first.Id, postB.Id, Report(), CancellationToken.None);

        Assert.Equal(3, await Read().PostReports.CountAsync());
    }

    [Fact]
    public async Task Concurrent_reports_from_the_same_user_leave_one_report_and_no_error()
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var post = await SeedAsync(author);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            Service().ReportAsync(reporter.Id, post.Id, Report(), CancellationToken.None)));

        Assert.Equal(1, await Read().PostReports.CountAsync());
    }

    [Fact]
    public async Task A_duplicate_report_committed_in_the_middle_of_a_report_is_handled_as_already_reported()
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var post = await SeedAsync(author);

        var competing = new BeforeFirstSave(async () =>
        {
            await using var db = database.NewContext();
            db.PostReports.Add(new PostReport { PostId = post.Id, ReporterId = reporter.Id, Reason = ReportReason.Spam });
            await db.SaveChangesAsync();
        });

        await Service(competing).ReportAsync(reporter.Id, post.Id, Report(ReportReason.InappropriateContent), CancellationToken.None); // must not throw

        var report = await Read().PostReports.AsNoTracking().SingleAsync();
        Assert.Equal(ReportReason.Spam, report.Reason); // the competing (first) one stands
    }

    [Fact]
    public async Task A_resolved_post_can_be_reported()
    {
        var author = await NewUserAsync();
        var reporter = await NewUserAsync();
        var post = await SeedAsync(author, configure: p => Resolved(p, Ago(1)));

        await Service().ReportAsync(reporter.Id, post.Id, Report(), CancellationToken.None);

        Assert.Equal(1, await Read().PostReports.CountAsync());
    }

    // =====================================================================================
    // Cancellation
    // =====================================================================================

    [Fact]
    public async Task A_cancelled_token_stops_every_operation_before_anything_changes()
    {
        var author = await NewUserAsync();
        var other = await NewUserAsync();
        var post = await SeedAsync(author);
        var token = Cancelled();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().GetFeedAsync(other.Id, Feed(), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().GetMyPostsAsync(author.Id, Paging(), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().GetSavedPostsAsync(other.Id, Paging(), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().GetDetailsAsync(other.Id, post.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().UpdateAsync(author.Id, post.Id, Edit(post, r => r.Description = "x"), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().ResolveAsync(author.Id, post.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().SaveAsync(other.Id, post.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().UnsaveAsync(other.Id, post.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().ReportAsync(other.Id, post.Id, Report(), token));

        var stored = await ReloadAsync(post.Id);
        Assert.Equal(PostStatus.Active, stored.Status);
        Assert.Null(stored.Description);
        Assert.Equal(0, await Read().SavedPosts.CountAsync());
        Assert.Equal(0, await Read().PostReports.CountAsync());
    }
}
