using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Comments;
using Reunio.Api.DTOs.Common;
using Reunio.Api.DTOs.Notifications;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services;
using Reunio.Api.Services.Mapping;

namespace Reunio.Api.Tests;

/// <summary>
/// DIRECT SERVICE TESTS: the real NotificationService, CommentService, PostService, PostMapper and EF Core on a real
/// (temporary LocalDB) database, called without HTTP. Status codes and JSON are covered by NotificationsHttpTests.
/// Only blob URLs are faked. The database lives as long as the class; every test starts from empty tables.
/// </summary>
public sealed class NotificationServiceTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private const double Lat = 44.4268;
    private const double Lon = 26.1025;

    private readonly TestTime _time = new();
    private readonly FakeBlobStorage _blobs = new();
    private readonly List<ReunioDbContext> _contexts = [];

    public async Task InitializeAsync()
    {
        // RelatedPostId is Restrict, so notifications go before the posts they point at. Posts then cascade the rest.
        await using var db = database.NewContext();
        await db.Notifications.ExecuteDeleteAsync();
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

    private PostMapper Mapper() => new(_blobs, Options.Create(new StorageOptions()));

    private NotificationService Service(params IInterceptor[] interceptors) => new(
        NewContext(interceptors), Mapper(), _time, NullLogger<NotificationService>.Instance);

    private CommentService Comments(params IInterceptor[] interceptors) => new(
        NewContext(interceptors), Mapper(), _time, NullLogger<CommentService>.Instance);

    private PostService Posts() => new(NewContext(), Mapper(), _time, NullLogger<PostService>.Instance);

    private ReunioDbContext Read() => NewContext();

    private DateTimeOffset Ago(int minutes) => _time.Now.AddMinutes(-minutes);

    private async Task<User> NewUserAsync(string name = "Test user", bool deleted = false)
    {
        var user = new User
        {
            ExternalUserId = $"ext-{Guid.NewGuid():N}",
            DisplayName = name,
            Email = $"{Guid.NewGuid():N}@example.test",
            ProfileImageBlobName = name == "Test user" ? null : $"{name.ToLowerInvariant()}.jpg",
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

    private async Task<Post> SeedPostAsync(User author, PostType type = PostType.Lost, Action<Post>? configure = null)
    {
        var post = new Post
        {
            AuthorId = author.Id,
            Type = type,
            Species = AnimalSpecies.Dog,
            AnimalName = type == PostType.Lost ? "Rex" : null,
            Description = "Friendly, red collar",
            Latitude = Lat,
            Longitude = Lon,
            IncidentAt = _time.Now.AddDays(-1),
            Status = PostStatus.Active,
            CreatedAt = Ago(120),
            UpdatedAt = Ago(120),
        };
        configure?.Invoke(post);

        await using var db = database.NewContext();
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post;
    }

    private async Task AddImagesAsync(Post post, params (string Blob, int SortOrder)[] images)
    {
        await using var db = database.NewContext();
        db.PostImages.AddRange(images.Select(image => new PostImage
        {
            PostId = post.Id,
            BlobName = image.Blob,
            ContentType = "image/jpeg",
            SortOrder = image.SortOrder,
        }));
        await db.SaveChangesAsync();
    }

    private async Task SaveAsync(User user, Post post)
    {
        await using var db = database.NewContext();
        db.SavedPosts.Add(new SavedPost { UserId = user.Id, PostId = post.Id, SavedAt = _time.Now });
        await db.SaveChangesAsync();
    }

    private async Task<Notification> SeedAsync(
        User recipient, Post post, NotificationType type, int minutesAgo,
        Post? related = null, DateTimeOffset? readAt = null, DateTimeOffset? at = null)
    {
        var notification = new Notification
        {
            RecipientId = recipient.Id,
            Type = type,
            PostId = post.Id,
            RelatedPostId = related?.Id,
            CreatedAt = at ?? Ago(minutesAgo),
            ReadAt = readAt,
        };

        await using var db = database.NewContext();
        db.Notifications.Add(notification);
        await db.SaveChangesAsync();
        return notification;
    }

    private async Task SetPreferenceAsync(User user, bool? activity = null, bool? reportUpdates = null, bool? deleted = null)
    {
        await using var db = database.NewContext();
        var row = await db.Users.SingleAsync(candidate => candidate.Id == user.Id);
        if (activity is not null)
        {
            row.NotifyActivity = activity.Value;
        }

        if (reportUpdates is not null)
        {
            row.NotifyReportUpdates = reportUpdates.Value;
        }

        if (deleted == true)
        {
            row.DeletedAt = _time.Now;
        }

        await db.SaveChangesAsync();
    }

    private static CursorQueryDto Paging(int limit = 20, string? cursor = null) => new() { Limit = limit, Cursor = cursor };

    private static CreateCommentRequestDto Comment(string text) => new() { Text = text };

    private static List<Guid> Ids(CursorPageDto<NotificationDto> page) => page.Items.Select(item => item.Id).ToList();

    private async Task<List<Notification>> StoredAsync() =>
        await Read().Notifications.AsNoTracking().ToListAsync();

    private static CancellationToken Cancelled()
    {
        var source = new CancellationTokenSource();
        source.Cancel();
        return source.Token;
    }

    /// <summary>Counts the commands a call sends (N+1 detection). Count queries may be readers or scalars.</summary>
    private sealed class QueryCounter : DbCommandInterceptor
    {
        public int Readers;
        public int Scalars;
        public int Writes;
        public int Queries => Readers + Scalars;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Readers);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Scalars);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Writes);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>Runs something once, right before the service's own SaveChanges.</summary>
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
    // Listing
    // =====================================================================================

    [Fact]
    public async Task A_user_with_no_notifications_gets_an_empty_page_in_one_query()
    {
        var me = await NewUserAsync();
        var counter = new QueryCounter();

        var page = await Service(counter).GetAsync(me.Id, Paging(), CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.Null(page.NextCursor);
        Assert.Equal(1, counter.Queries);
        Assert.Equal(0, counter.Writes);
    }

    [Fact]
    public async Task Notifications_are_newest_first_and_only_the_callers()
    {
        var me = await NewUserAsync("Ana");
        var other = await NewUserAsync("Vlad");
        var post = await SeedPostAsync(me);
        var theirs = await SeedPostAsync(other);
        var oldest = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 30);
        var middle = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 15);
        var newest = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 1);
        await SeedAsync(other, theirs, NotificationType.Activity, minutesAgo: 0);

        var page = await Service().GetAsync(me.Id, Paging(), CancellationToken.None);

        Assert.Equal([newest.Id, middle.Id, oldest.Id], Ids(page));
        Assert.All(page.Items, item => Assert.Equal(NotificationType.Activity, item.Type));
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task An_unknown_user_id_sees_nothing()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 1);

        var page = await Service().GetAsync(Guid.NewGuid(), Paging(), CancellationToken.None);

        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task Pages_follow_the_cursor_without_gaps_repeats_or_a_cursor_past_the_end()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var seeded = new List<Notification>();
        for (var minutes = 1; minutes <= 5; minutes++)
        {
            seeded.Add(await SeedAsync(me, post, NotificationType.Activity, minutes));
        }

        var everything = Ids(await Service().GetAsync(me.Id, Paging(50), CancellationToken.None));

        var paged = new List<Guid>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await Service().GetAsync(me.Id, Paging(2, cursor), CancellationToken.None);
            Assert.True(page.Items.Count is 1 or 2);
            if (pages < 2)
            {
                Assert.NotNull(page.NextCursor);
            }

            paged.AddRange(Ids(page));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor is not null && pages < 10);

        Assert.Equal(3, pages);
        Assert.Equal(everything, paged);
        Assert.Equal(seeded.Select(item => item.Id), everything); // minutesAgo 1 is inserted first and is the newest
        Assert.Equal(5, paged.Distinct().Count());
    }

    [Fact]
    public async Task A_page_that_ends_exactly_on_the_last_row_has_no_next_cursor()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        for (var minutes = 1; minutes <= 3; minutes++)
        {
            await SeedAsync(me, post, NotificationType.Activity, minutes);
        }

        var exact = await Service().GetAsync(me.Id, Paging(3), CancellationToken.None);
        var shortOfOne = await Service().GetAsync(me.Id, Paging(2), CancellationToken.None);
        var rest = await Service().GetAsync(me.Id, Paging(2, shortOfOne.NextCursor), CancellationToken.None);

        Assert.Equal(3, exact.Items.Count);
        Assert.Null(exact.NextCursor);
        Assert.NotNull(shortOfOne.NextCursor);
        Assert.Single(rest.Items);
        Assert.Null(rest.NextCursor);
        Assert.DoesNotContain(rest.Items[0].Id, Ids(shortOfOne));
    }

    [Fact]
    public async Task The_row_the_cursor_points_at_is_excluded_and_so_is_everything_newer()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var oldest = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 30);
        var middle = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 15);
        var newest = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 1);

        var cursor = new PageCursor(middle.CreatedAt, middle.Id).Encode();
        var page = await Service().GetAsync(me.Id, Paging(20, cursor), CancellationToken.None);

        Assert.Equal([oldest.Id], Ids(page));
        Assert.DoesNotContain(middle.Id, Ids(page));
        Assert.DoesNotContain(newest.Id, Ids(page));
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task Notifications_created_at_the_same_instant_are_ordered_stably_and_paged_without_gaps()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var sameInstant = Ago(5);
        for (var index = 0; index < 7; index++)
        {
            await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 0, at: sameInstant);
        }

        var everything = Ids(await Service().GetAsync(me.Id, Paging(50), CancellationToken.None));

        var paged = new List<Guid>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await Service().GetAsync(me.Id, Paging(2, cursor), CancellationToken.None);
            paged.AddRange(Ids(page));
            cursor = page.NextCursor;
            pages++;
        }
        while (cursor is not null && pages < 10);

        Assert.Equal(7, everything.Distinct().Count());
        Assert.Equal(4, pages);
        Assert.Equal(everything, paged);
    }

    [Fact]
    public async Task A_notification_that_arrives_while_paging_does_not_shift_the_later_pages()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var seeded = new List<Notification>();
        for (var minutes = 2; minutes <= 6; minutes++)
        {
            seeded.Add(await SeedAsync(me, post, NotificationType.Activity, minutes)); // [0] is the newest
        }

        var first = await Service().GetAsync(me.Id, Paging(2), CancellationToken.None);
        var newcomer = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 0);
        var older = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 60);

        var second = await Service().GetAsync(me.Id, Paging(2, first.NextCursor), CancellationToken.None);
        var third = await Service().GetAsync(me.Id, Paging(2, second.NextCursor), CancellationToken.None);

        Assert.Equal([seeded[2].Id, seeded[3].Id], Ids(second));
        Assert.Equal([seeded[4].Id, older.Id], Ids(third));
        Assert.Null(third.NextCursor);
        Assert.DoesNotContain(newcomer.Id, Ids(second).Concat(Ids(third)));
    }

    [Fact]
    public async Task A_possible_match_carries_both_posts_the_main_photo_the_bookmark_and_a_blurred_pin()
    {
        var me = await NewUserAsync("Ana");
        var author = await NewUserAsync("Vlad");
        var mine = await SeedPostAsync(me, configure: post =>
        {
            post.IsLocationApproximate = true;
            post.AnimalName = "Bruno";
        });
        var found = await SeedPostAsync(author, PostType.Found, post =>
        {
            post.IsLocationApproximate = true;
            post.Latitude = 44.4312;
            post.Longitude = 26.1088;
            post.Description = "Small dark dog near the park";
        });
        await AddImagesAsync(found, ("posts/second.jpg", 1), ("posts/main.jpg", 0));
        await SaveAsync(me, found);
        var notification = await SeedAsync(me, found, NotificationType.PossibleMatch, minutesAgo: 5, related: mine);

        var item = Assert.Single((await Service().GetAsync(me.Id, Paging(), CancellationToken.None)).Items);

        Assert.Equal(notification.Id, item.Id);
        Assert.Equal(NotificationType.PossibleMatch, item.Type);
        Assert.Equal(notification.CreatedAt, item.CreatedAt);
        Assert.Null(item.ReadAt);
        Assert.Equal(found.Id, item.Post.Id);
        Assert.Equal(PostType.Found, item.Post.Type);
        Assert.Equal("Vlad", item.Post.Author.DisplayName);
        Assert.Equal("https://blobs.test/ProfileImages/vlad.jpg", item.Post.Author.ProfileImageUrl);
        Assert.False(item.Post.Author.IsDeleted);
        Assert.Contains("main.jpg", item.Post.MainImageUrl);
        Assert.DoesNotContain("second.jpg", item.Post.MainImageUrl);
        Assert.True(item.Post.IsSaved);
        Assert.True(item.Post.IsLocationApproximate);
        var (blurredLat, blurredLon) = GeoMath.SnapToGrid(44.4312, 26.1088);
        Assert.Equal(blurredLat, item.Post.Latitude);
        Assert.Equal(blurredLon, item.Post.Longitude);
        Assert.NotEqual(44.4312, item.Post.Latitude);

        Assert.NotNull(item.RelatedPost);
        Assert.Equal(mine.Id, item.RelatedPost.Id);
        Assert.Equal("Bruno", item.RelatedPost.AnimalName);
        Assert.Equal("Ana", item.RelatedPost.Author.DisplayName);
        Assert.False(item.RelatedPost.IsSaved);
        Assert.Equal(Lat, item.RelatedPost.Latitude); // the recipient's own report stays exact
        Assert.Equal(Lon, item.RelatedPost.Longitude);
    }

    [Fact]
    public async Task An_activity_notification_has_no_related_post_and_the_owner_sees_their_own_exact_pin()
    {
        var me = await NewUserAsync("Ana");
        var post = await SeedPostAsync(me, configure: post => post.IsLocationApproximate = true);
        await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 3);

        var item = Assert.Single((await Service().GetAsync(me.Id, Paging(), CancellationToken.None)).Items);

        Assert.Equal(NotificationType.Activity, item.Type);
        Assert.Null(item.RelatedPost);
        Assert.Equal(Lat, item.Post.Latitude);
        Assert.Equal(Lon, item.Post.Longitude);
        Assert.False(item.Post.IsSaved);
        Assert.Equal(PostStatus.Active, item.Post.Status);
    }

    [Fact]
    public async Task A_resolved_post_stays_on_the_notification()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me, configure: post =>
        {
            post.Status = PostStatus.Resolved;
            post.ResolvedAt = Ago(5);
        });
        await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 10);

        var item = Assert.Single((await Service().GetAsync(me.Id, Paging(), CancellationToken.None)).Items);

        Assert.Equal(PostStatus.Resolved, item.Post.Status);
    }

    [Fact]
    public async Task A_page_of_many_notifications_costs_a_fixed_number_of_queries_and_tracks_nothing()
    {
        var me = await NewUserAsync();
        var other = await NewUserAsync("Vlad");
        var related = await SeedPostAsync(me);
        for (var index = 1; index <= 8; index++)
        {
            var post = await SeedPostAsync(other, PostType.Found, candidate =>
            {
                candidate.CreatedAt = Ago(index);
                candidate.Latitude = Lat + index * 0.01;
            });
            await AddImagesAsync(post, ($"posts/{index}/1.jpg", 1), ($"posts/{index}/0.jpg", 0));
            await AddImagesAsync(related, ($"mine/{index}.jpg", index)); // extra photos must not multiply the page
            await SeedAsync(
                me, post, index % 2 == 0 ? NotificationType.PossibleMatch : NotificationType.Activity,
                minutesAgo: index,
                related: index % 2 == 0 ? related : null);
        }

        var db = NewContext();
        var counter = new QueryCounter();
        var service = new NotificationService(db, Mapper(), _time, NullLogger<NotificationService>.Instance);
        var counting = new NotificationService(NewContext(counter), Mapper(), _time, NullLogger<NotificationService>.Instance);
        var page = await service.GetAsync(me.Id, Paging(), CancellationToken.None);
        var measured = await counting.GetAsync(me.Id, Paging(), CancellationToken.None);

        Assert.Equal(8, page.Items.Count);
        Assert.Equal(8, page.Items.Select(item => item.Id).Distinct().Count());
        Assert.Equal(Ids(page), Ids(measured));
        Assert.All(page.Items, item => Assert.NotNull(item.Post.MainImageUrl));
        Assert.Equal(4, page.Items.Count(item => item.RelatedPost is not null));
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.True(
            counter.Queries == 4,
            $"Expected 4 queries, got {counter.Queries} (readers {counter.Readers}, scalars {counter.Scalars}, writes {counter.Writes}).");
        Assert.Equal(0, counter.Writes);
    }

    [Fact]
    public async Task The_unread_count_is_only_the_callers_unread_rows_and_one_query()
    {
        var me = await NewUserAsync();
        var other = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var theirs = await SeedPostAsync(other);
        await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 3);
        await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 2);
        await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 1, readAt: Ago(1));
        await SeedAsync(other, theirs, NotificationType.Activity, minutesAgo: 1);

        var counter = new QueryCounter();
        var count = await Service(counter).GetUnreadCountAsync(me.Id, CancellationToken.None);

        Assert.Equal(2, count);
        Assert.Equal(0, await Service().GetUnreadCountAsync(Guid.NewGuid(), CancellationToken.None));
        Assert.Equal(1, counter.Queries);
        Assert.Equal(0, counter.Writes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public async Task A_limit_outside_1_to_50_is_rejected(int limit)
    {
        var me = await NewUserAsync();

        var failure = await Assert.ThrowsAsync<BadRequestException>(
            () => Service().GetAsync(me.Id, Paging(limit), CancellationToken.None));

        Assert.Contains("1", failure.Message);
        Assert.Contains("50", failure.Message);
    }

    [Fact]
    public async Task A_malformed_cursor_is_rejected_and_a_well_formed_one_on_an_empty_list_is_an_empty_page()
    {
        var me = await NewUserAsync();

        await Assert.ThrowsAsync<BadRequestException>(
            () => Service().GetAsync(me.Id, Paging(cursor: "AAAA"), CancellationToken.None));

        var cursor = new PageCursor(_time.Now, Guid.NewGuid()).Encode();
        var page = await Service().GetAsync(me.Id, Paging(cursor: cursor), CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task A_missing_paging_argument_is_rejected()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => Service().GetAsync(Guid.NewGuid(), null!, CancellationToken.None));
    }

    // =====================================================================================
    // Mark read
    // =====================================================================================

    [Fact]
    public async Task Marking_an_unread_notification_sets_ReadAt_from_the_clock_and_leaves_the_post_alone()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me, configure: candidate => candidate.Description = "Keep me");
        var notification = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 4);
        _time.Now = new DateTimeOffset(2030, 5, 1, 10, 0, 0, TimeSpan.Zero);
        var counter = new QueryCounter();

        await Service(counter).MarkReadAsync(me.Id, notification.Id, CancellationToken.None);

        var stored = await Read().Notifications.AsNoTracking().SingleAsync();
        var storedPost = await Read().Posts.AsNoTracking().SingleAsync();
        Assert.Equal(_time.Now, stored.ReadAt);
        Assert.Equal(notification.CreatedAt, stored.CreatedAt);
        Assert.Equal(PostStatus.Active, storedPost.Status);
        Assert.Null(storedPost.ResolvedAt);
        Assert.Equal("Keep me", storedPost.Description);
        Assert.Equal(1, counter.Writes);
        Assert.Equal(0, counter.Queries);
    }

    [Fact]
    public async Task Marking_an_already_read_notification_keeps_the_original_time()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var readAt = new DateTimeOffset(2020, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var notification = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 10, readAt: readAt);
        _time.Now = new DateTimeOffset(2030, 5, 1, 10, 0, 0, TimeSpan.Zero);
        var counter = new QueryCounter();

        await Service(counter).MarkReadAsync(me.Id, notification.Id, CancellationToken.None);

        Assert.Equal(readAt, (await Read().Notifications.AsNoTracking().SingleAsync()).ReadAt);
        Assert.Equal(1, counter.Writes); // the conditional update matches nothing
        Assert.Equal(1, counter.Queries); // then we check that the row is ours
    }

    [Fact]
    public async Task Marking_someone_elses_notification_is_not_found_and_does_not_change_it()
    {
        var me = await NewUserAsync();
        var other = await NewUserAsync();
        var post = await SeedPostAsync(other);
        var notification = await SeedAsync(other, post, NotificationType.Activity, minutesAgo: 2);

        var failure = await Assert.ThrowsAsync<NotFoundException>(
            () => Service().MarkReadAsync(me.Id, notification.Id, CancellationToken.None));

        Assert.Equal("The notification was not found.", failure.Message);
        Assert.Null((await Read().Notifications.AsNoTracking().SingleAsync()).ReadAt);
    }

    [Fact]
    public async Task Marking_a_missing_notification_is_not_found()
    {
        var me = await NewUserAsync();

        var failure = await Assert.ThrowsAsync<NotFoundException>(
            () => Service().MarkReadAsync(me.Id, Guid.NewGuid(), CancellationToken.None));

        Assert.Equal("The notification was not found.", failure.Message);
    }

    [Fact]
    public async Task Marking_one_does_not_mark_the_others()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var first = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 3);
        var second = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 1);

        await Service().MarkReadAsync(me.Id, first.Id, CancellationToken.None);

        var stored = await StoredAsync();
        Assert.NotNull(stored.Single(item => item.Id == first.Id).ReadAt);
        Assert.Null(stored.Single(item => item.Id == second.Id).ReadAt);
        Assert.Equal(1, await Service().GetUnreadCountAsync(me.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_marks_of_the_same_notification_all_succeed_and_leave_one_ReadAt()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var notification = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 2);
        _time.Now = new DateTimeOffset(2030, 5, 1, 10, 0, 0, TimeSpan.Zero);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            Service().MarkReadAsync(me.Id, notification.Id, CancellationToken.None)));

        var stored = await Read().Notifications.AsNoTracking().SingleAsync();
        Assert.Equal(_time.Now, stored.ReadAt);
        Assert.Equal(PostStatus.Active, (await Read().Posts.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task Marking_all_sets_only_the_callers_unread_rows_and_keeps_an_existing_ReadAt()
    {
        var me = await NewUserAsync();
        var other = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var theirs = await SeedPostAsync(other);
        var already = new DateTimeOffset(2020, 6, 1, 8, 0, 0, TimeSpan.Zero);
        var read = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 20, readAt: already);
        var unread = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 5);
        var foreign = await SeedAsync(other, theirs, NotificationType.Activity, minutesAgo: 1);
        _time.Now = new DateTimeOffset(2030, 5, 1, 10, 0, 0, TimeSpan.Zero);
        var counter = new QueryCounter();

        await Service(counter).MarkAllReadAsync(me.Id, CancellationToken.None);
        await Service().MarkAllReadAsync(me.Id, CancellationToken.None); // nothing left unread: still succeeds

        var stored = await StoredAsync();
        Assert.Equal(already, stored.Single(item => item.Id == read.Id).ReadAt);
        Assert.Equal(_time.Now, stored.Single(item => item.Id == unread.Id).ReadAt);
        Assert.Null(stored.Single(item => item.Id == foreign.Id).ReadAt);
        Assert.Equal(0, await Service().GetUnreadCountAsync(me.Id, CancellationToken.None));
        Assert.Equal(1, await Service().GetUnreadCountAsync(other.Id, CancellationToken.None));
        Assert.Equal(1, counter.Writes);
        Assert.Equal(0, counter.Queries);
    }

    [Fact]
    public async Task Marking_all_when_there_is_nothing_unread_does_not_write_a_new_timestamp()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var readAt = new DateTimeOffset(2021, 2, 3, 4, 5, 6, TimeSpan.Zero);
        await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 4, readAt: readAt);
        _time.Now = new DateTimeOffset(2030, 5, 1, 10, 0, 0, TimeSpan.Zero);

        await Service().MarkAllReadAsync(me.Id, CancellationToken.None);

        Assert.Equal(readAt, (await Read().Notifications.AsNoTracking().SingleAsync()).ReadAt);
    }

    [Fact]
    public async Task Concurrent_mark_all_calls_leave_every_unread_row_read_once()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var seeded = new List<Notification>();
        for (var index = 1; index <= 4; index++)
        {
            seeded.Add(await SeedAsync(me, post, NotificationType.Activity, minutesAgo: index));
        }

        _time.Now = new DateTimeOffset(2030, 5, 1, 10, 0, 0, TimeSpan.Zero);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Service().MarkAllReadAsync(me.Id, CancellationToken.None)));

        var stored = await StoredAsync();
        Assert.Equal(4, stored.Count);
        Assert.All(stored, item => Assert.Equal(_time.Now, item.ReadAt));
        Assert.Equal(seeded.Select(item => item.Id).ToHashSet(), stored.Select(item => item.Id).ToHashSet());
    }

    // =====================================================================================
    // Creating activity notifications
    // =====================================================================================

    [Fact]
    public async Task A_comment_on_someone_elses_post_notifies_the_owner_at_the_clock_time_and_nobody_else()
    {
        var owner = await NewUserAsync("Ana");
        var commenter = await NewUserAsync("Vlad");
        var bystander = await NewUserAsync("Ioana");
        var post = await SeedPostAsync(owner);
        _time.Now = new DateTimeOffset(2030, 5, 1, 10, 0, 0, TimeSpan.Zero);
        Assert.True((await Read().Users.AsNoTracking().SingleAsync(user => user.Id == owner.Id)).NotifyActivity);

        var comment = await Comments().AddAsync(commenter.Id, post.Id, Comment("I saw him near the park"), CancellationToken.None);

        var stored = Assert.Single(await StoredAsync());
        Assert.Equal(NotificationType.Activity, stored.Type);
        Assert.Equal(owner.Id, stored.RecipientId);
        Assert.Equal(post.Id, stored.PostId);
        Assert.Null(stored.RelatedPostId);
        Assert.Equal(_time.Now, stored.CreatedAt);
        Assert.Equal(comment.CreatedAt, stored.CreatedAt);
        Assert.Null(stored.ReadAt);
        Assert.Equal(1, await Service().GetUnreadCountAsync(owner.Id, CancellationToken.None));
        Assert.Equal(0, await Service().GetUnreadCountAsync(commenter.Id, CancellationToken.None));
        Assert.Equal(0, await Service().GetUnreadCountAsync(bystander.Id, CancellationToken.None));

        var listed = Assert.Single((await Service().GetAsync(owner.Id, Paging(), CancellationToken.None)).Items);
        Assert.Equal(post.Id, listed.Post.Id);
        Assert.Null(listed.RelatedPost);
    }

    [Fact]
    public async Task Commenting_on_your_own_post_creates_no_notification()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        Assert.True((await Read().Users.AsNoTracking().SingleAsync(user => user.Id == owner.Id)).NotifyActivity);

        await Comments().AddAsync(owner.Id, post.Id, Comment("Still missing"), CancellationToken.None);

        Assert.Empty(await StoredAsync());
        Assert.Equal(1, await Read().Comments.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task A_second_comment_is_a_second_notification_and_other_commenters_are_not_notified()
    {
        var owner = await NewUserAsync();
        var first = await NewUserAsync("Vlad");
        var second = await NewUserAsync("Ioana");
        var post = await SeedPostAsync(owner);

        await Comments().AddAsync(first.Id, post.Id, Comment("First"), CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(2));
        await Comments().AddAsync(second.Id, post.Id, Comment("Second"), CancellationToken.None);
        _time.Advance(TimeSpan.FromMinutes(2));
        await Comments().AddAsync(first.Id, post.Id, Comment("First"), CancellationToken.None); // same text, new event

        var stored = await StoredAsync();
        Assert.Equal(3, stored.Count);
        Assert.All(stored, item =>
        {
            Assert.Equal(owner.Id, item.RecipientId);
            Assert.Equal(NotificationType.Activity, item.Type);
            Assert.Equal(post.Id, item.PostId);
        });
        Assert.Equal(3, stored.Select(item => item.Id).Distinct().Count());
        Assert.Equal(0, await Service().GetUnreadCountAsync(first.Id, CancellationToken.None));
        Assert.Equal(0, await Service().GetUnreadCountAsync(second.Id, CancellationToken.None));

        var page = await Service().GetAsync(owner.Id, Paging(), CancellationToken.None);
        Assert.Equal(3, page.Items.Count);
        Assert.True(page.Items[0].CreatedAt > page.Items[1].CreatedAt);
    }

    [Fact]
    public async Task An_owner_who_turned_activity_notifications_off_is_not_notified_and_the_comment_is_kept()
    {
        var owner = await NewUserAsync();
        var commenter = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        await SetPreferenceAsync(owner, activity: false);

        await Comments().AddAsync(commenter.Id, post.Id, Comment("Hello"), CancellationToken.None);

        Assert.Empty(await StoredAsync());
        Assert.Equal(1, await Read().Comments.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task A_deleted_owner_is_not_notified_even_when_the_activity_preference_is_still_on()
    {
        var owner = await NewUserAsync();
        var commenter = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        await SetPreferenceAsync(owner, activity: true, deleted: true);

        await Comments().AddAsync(commenter.Id, post.Id, Comment("Hello"), CancellationToken.None);

        Assert.Empty(await StoredAsync());
        Assert.Equal(1, await Read().Comments.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task An_anonymized_owner_is_not_notified()
    {
        var owner = await NewUserAsync(deleted: true);
        var commenter = await NewUserAsync();
        var post = await SeedPostAsync(owner);

        await Comments().AddAsync(commenter.Id, post.Id, Comment("Hello"), CancellationToken.None);

        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task A_comment_on_a_resolved_post_still_notifies_the_owner()
    {
        var owner = await NewUserAsync();
        var commenter = await NewUserAsync();
        var post = await SeedPostAsync(owner, configure: candidate =>
        {
            candidate.Status = PostStatus.Resolved;
            candidate.ResolvedAt = Ago(5);
        });

        await Comments().AddAsync(commenter.Id, post.Id, Comment("Glad he is home"), CancellationToken.None);

        var stored = Assert.Single(await StoredAsync());
        Assert.Equal(NotificationType.Activity, stored.Type);
        Assert.Equal(owner.Id, stored.RecipientId);
    }

    [Fact]
    public async Task Turning_the_preference_off_later_does_not_remove_a_notification_already_created()
    {
        var owner = await NewUserAsync();
        var commenter = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        await Comments().AddAsync(commenter.Id, post.Id, Comment("Hello"), CancellationToken.None);
        await SetPreferenceAsync(owner, activity: false);

        var page = await Service().GetAsync(owner.Id, Paging(), CancellationToken.None);

        Assert.Single(page.Items);
        await Comments().AddAsync(commenter.Id, post.Id, Comment("Again"), CancellationToken.None);
        Assert.Single(await StoredAsync()); // the second comment is stored, but not notified
        Assert.Equal(2, await Read().Comments.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task A_rejected_comment_and_a_comment_on_a_missing_post_create_no_notification()
    {
        var owner = await NewUserAsync();
        var commenter = await NewUserAsync();
        var post = await SeedPostAsync(owner);

        await Assert.ThrowsAsync<BadRequestException>(
            () => Comments().AddAsync(commenter.Id, post.Id, Comment("   "), CancellationToken.None));
        await Assert.ThrowsAsync<NotFoundException>(
            () => Comments().AddAsync(commenter.Id, Guid.NewGuid(), Comment("Hello"), CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedException>(
            () => Comments().AddAsync(Guid.NewGuid(), post.Id, Comment("Hello"), CancellationToken.None));

        Assert.Empty(await StoredAsync());
        Assert.Equal(0, await Read().Comments.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task A_comment_whose_post_disappears_during_the_save_leaves_neither_row()
    {
        var owner = await NewUserAsync();
        var commenter = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        var vanishing = new BeforeFirstSave(async () =>
        {
            await using var other = database.NewContext();
            await other.Posts.Where(candidate => candidate.Id == post.Id).ExecuteDeleteAsync();
        });

        await Assert.ThrowsAsync<NotFoundException>(
            () => Comments(vanishing).AddAsync(commenter.Id, post.Id, Comment("Too late"), CancellationToken.None));

        Assert.Empty(await StoredAsync());
        Assert.Equal(0, await Read().Comments.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task Concurrent_comments_each_create_one_notification_for_the_owner()
    {
        var owner = await NewUserAsync();
        var first = await NewUserAsync("Vlad");
        var second = await NewUserAsync("Ioana");
        var post = await SeedPostAsync(owner);

        await Task.WhenAll(
            Comments().AddAsync(first.Id, post.Id, Comment("One"), CancellationToken.None),
            Comments().AddAsync(second.Id, post.Id, Comment("Two"), CancellationToken.None));

        var stored = await StoredAsync();
        Assert.Equal(2, stored.Count);
        Assert.All(stored, item => Assert.Equal(owner.Id, item.RecipientId));
        Assert.Equal(2, stored.Select(item => item.Id).Distinct().Count());
        Assert.Equal(2, await Read().Comments.AsNoTracking().CountAsync());
    }

    // =====================================================================================
    // Resolve
    // =====================================================================================

    [Fact]
    public async Task Resolving_a_post_does_not_notify_the_author_or_anyone_watching_it()
    {
        var author = await NewUserAsync();
        var commenter = await NewUserAsync();
        var saver = await NewUserAsync();
        var post = await SeedPostAsync(author);
        await SaveAsync(saver, post);
        await SetPreferenceAsync(author, reportUpdates: true);
        await Comments().AddAsync(commenter.Id, post.Id, Comment("Any news?"), CancellationToken.None);
        var before = Assert.Single(await StoredAsync());
        Assert.Equal(NotificationType.Activity, before.Type);

        await Posts().ResolveAsync(author.Id, post.Id, CancellationToken.None);

        var stored = await StoredAsync();
        var only = Assert.Single(stored);
        Assert.Equal(before.Id, only.Id);
        Assert.Equal(NotificationType.Activity, only.Type);
        Assert.Null(only.ReadAt);
        Assert.DoesNotContain(stored, item => item.Type == NotificationType.ReportUpdate);
        Assert.Equal(0, await Service().GetUnreadCountAsync(commenter.Id, CancellationToken.None));
        Assert.Equal(0, await Service().GetUnreadCountAsync(saver.Id, CancellationToken.None));
        Assert.Equal(PostStatus.Resolved, (await Read().Posts.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task Resolving_again_and_resolving_concurrently_still_create_no_report_update()
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);
        await SetPreferenceAsync(author, reportUpdates: true);

        await Posts().ResolveAsync(author.Id, post.Id, CancellationToken.None);
        _time.Advance(TimeSpan.FromHours(2));
        await Posts().ResolveAsync(author.Id, post.Id, CancellationToken.None);

        var another = await SeedPostAsync(author, configure: candidate => candidate.AnimalName = "Mia");
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Posts().ResolveAsync(author.Id, another.Id, CancellationToken.None)));

        Assert.Empty(await StoredAsync());
        var posts = await Read().Posts.AsNoTracking().ToListAsync();
        Assert.All(posts, item => Assert.Equal(PostStatus.Resolved, item.Status));
        Assert.Equal(2, posts.Select(item => item.ResolvedAt).Distinct().Count()); // each post keeps its own time
    }

    [Fact]
    public async Task Someone_else_still_cannot_resolve_and_that_attempt_creates_no_notification()
    {
        var author = await NewUserAsync();
        var stranger = await NewUserAsync();
        var post = await SeedPostAsync(author);

        await Assert.ThrowsAsync<ForbiddenException>(() => Posts().ResolveAsync(stranger.Id, post.Id, CancellationToken.None));

        Assert.Empty(await StoredAsync());
        Assert.Equal(PostStatus.Active, (await Read().Posts.AsNoTracking().SingleAsync()).Status);
    }

    // =====================================================================================
    // Cancellation
    // =====================================================================================

    [Fact]
    public async Task A_cancelled_token_cancels_the_operations_and_marks_nothing()
    {
        var me = await NewUserAsync();
        var post = await SeedPostAsync(me);
        var notification = await SeedAsync(me, post, NotificationType.Activity, minutesAgo: 1);
        var token = Cancelled();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().GetAsync(me.Id, Paging(), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().GetUnreadCountAsync(me.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().MarkReadAsync(me.Id, notification.Id, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().MarkAllReadAsync(me.Id, token));

        Assert.Null((await Read().Notifications.AsNoTracking().SingleAsync()).ReadAt);
    }
}
