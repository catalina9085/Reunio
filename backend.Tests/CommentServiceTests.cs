using System.Data.Common;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Comments;
using Reunio.Api.DTOs.Common;
using Reunio.Api.Models;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services;
using Reunio.Api.Services.Mapping;

namespace Reunio.Api.Tests;

/// <summary>
/// DIRECT SERVICE TESTS: the real CommentService, PostMapper and EF Core on a real (temporary LocalDB) database,
/// called without HTTP. Status codes and JSON are covered by CommentsHttpTests. Only blob URLs are faked.
/// The database lives as long as the class (the fixture drops it); every test starts from empty tables.
/// </summary>
public sealed class CommentServiceTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private readonly TestTime _time = new();
    private readonly FakeBlobStorage _blobs = new();
    private readonly List<ReunioDbContext> _contexts = [];

    public async Task InitializeAsync()
    {
        // Posts cascade to their comments; users can only go once their posts and comments are gone.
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

    private CommentService Service(params IInterceptor[] interceptors) => new(
        NewContext(interceptors),
        new PostMapper(_blobs, Options.Create(new StorageOptions())),
        _time,
        NullLogger<CommentService>.Instance);

    /// <summary>Always a fresh context: assertions never see what a previous tracker remembers.</summary>
    private ReunioDbContext Read() => NewContext();

    private DateTimeOffset Ago(int minutes) => _time.Now.AddMinutes(-minutes);

    private async Task<User> NewUserAsync(string name = "Test user", bool deleted = false, string? photo = null)
    {
        var user = new User
        {
            ExternalUserId = $"ext-{Guid.NewGuid():N}",
            DisplayName = name,
            Email = $"{Guid.NewGuid():N}@example.test",
            ProfileImageBlobName = photo,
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

    private async Task<Post> SeedPostAsync(User author, Action<Post>? configure = null)
    {
        var post = new Post
        {
            AuthorId = author.Id,
            Type = PostType.Lost,
            Species = AnimalSpecies.Dog,
            AnimalName = "Rex",
            Latitude = 44.4268,
            Longitude = 26.1025,
            IncidentAt = _time.Now.AddDays(-1),
            Status = PostStatus.Active,
            CreatedAt = Ago(60),
            UpdatedAt = Ago(60),
        };
        configure?.Invoke(post);

        await using var db = database.NewContext();
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post;
    }

    private static void Resolved(Post post)
    {
        post.Status = PostStatus.Resolved;
        post.ResolvedAt = DateTimeOffset.UtcNow;
    }

    private async Task<Comment> SeedCommentAsync(
        Post post, User author, string text = "A comment", int minutesAgo = 10, DateTimeOffset? at = null)
    {
        var comment = new Comment
        {
            PostId = post.Id,
            AuthorId = author.Id,
            Text = text,
            CreatedAt = at ?? Ago(minutesAgo),
        };

        await using var db = database.NewContext();
        db.Comments.Add(comment);
        await db.SaveChangesAsync();
        return comment;
    }

    private static CursorQueryDto Paging(int limit = 20, string? cursor = null) => new() { Limit = limit, Cursor = cursor };

    private static CreateCommentRequestDto Request(string? text) => new() { Text = text! };

    private static List<Guid> Ids(CursorPageDto<CommentDto> page) => page.Items.Select(item => item.Id).ToList();

    private static CancellationToken Cancelled()
    {
        var source = new CancellationTokenSource();
        source.Cancel();
        return source.Token;
    }

    private async Task<int> CountCommentsAsync(Guid postId) =>
        await Read().Comments.AsNoTracking().CountAsync(comment => comment.PostId == postId);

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

    /// <summary>Runs something (e.g. a competing delete) once, right before the service's own SaveChanges.</summary>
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
    public async Task A_post_without_comments_has_an_empty_page_without_a_cursor()
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);

        var page = await Service().GetAsync(post.Id, Paging(), CancellationToken.None);

        Assert.Empty(page.Items);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task Listing_the_comments_of_a_missing_post_is_not_found()
    {
        await Assert.ThrowsAsync<NotFoundException>(
            () => Service().GetAsync(Guid.NewGuid(), Paging(), CancellationToken.None));
    }

    [Fact]
    public async Task The_paging_is_validated_before_the_post_is_looked_up()
    {
        // The paging is checked first (a malformed request is a 400 whatever the post is) ...
        await Assert.ThrowsAsync<BadRequestException>(
            () => Service().GetAsync(Guid.NewGuid(), Paging(cursor: "AAAA"), CancellationToken.None));

        // ... and a well-formed one for a missing post is a 404.
        var cursor = new PageCursor(_time.Now, Guid.NewGuid()).Encode();
        await Assert.ThrowsAsync<NotFoundException>(
            () => Service().GetAsync(Guid.NewGuid(), Paging(cursor: cursor), CancellationToken.None));
    }

    [Fact]
    public async Task Comments_are_listed_oldest_first_with_the_fields_of_the_dto()
    {
        var author = await NewUserAsync("Ana");
        var neighbour = await NewUserAsync("Mihai");
        var post = await SeedPostAsync(author);
        var newest = await SeedCommentAsync(post, author, "Third", minutesAgo: 1);
        var oldest = await SeedCommentAsync(post, neighbour, "First", minutesAgo: 30);
        var middle = await SeedCommentAsync(post, author, "Second", minutesAgo: 15);

        var page = await Service().GetAsync(post.Id, Paging(), CancellationToken.None);

        Assert.Equal([oldest.Id, middle.Id, newest.Id], Ids(page));
        Assert.Null(page.NextCursor);
        var first = page.Items[0];
        Assert.Equal(post.Id, first.PostId);
        Assert.Equal("First", first.Text);
        Assert.Equal(oldest.CreatedAt, first.CreatedAt);
        Assert.Equal(neighbour.Id, first.Author.Id);
        Assert.Equal("Mihai", first.Author.DisplayName);
        Assert.False(first.Author.IsDeleted);
    }

    [Fact]
    public async Task Only_the_comments_of_the_requested_post_are_listed()
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);
        var other = await SeedPostAsync(author);
        var mine = await SeedCommentAsync(post, author);
        await SeedCommentAsync(other, author);

        var page = await Service().GetAsync(post.Id, Paging(), CancellationToken.None);

        Assert.Equal([mine.Id], Ids(page));
    }

    [Fact]
    public async Task The_comments_of_a_resolved_post_are_still_listed()
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author, Resolved);
        var comment = await SeedCommentAsync(post, author);

        var page = await Service().GetAsync(post.Id, Paging(), CancellationToken.None);

        Assert.Equal([comment.Id], Ids(page));
    }

    [Fact]
    public async Task The_author_has_a_photo_url_and_a_deleted_author_is_flagged_without_personal_data()
    {
        var author = await NewUserAsync();
        var withPhoto = await NewUserAsync("Ana", photo: "ana.jpg");
        var gone = await NewUserAsync("Original name", deleted: true);
        var post = await SeedPostAsync(author);
        await SeedCommentAsync(post, withPhoto, minutesAgo: 3);
        await SeedCommentAsync(post, gone, minutesAgo: 2);
        await SeedCommentAsync(post, author, minutesAgo: 1);

        var page = await Service().GetAsync(post.Id, Paging(), CancellationToken.None);

        Assert.Equal("https://blobs.test/ProfileImages/ana.jpg", page.Items[0].Author.ProfileImageUrl);
        Assert.True(page.Items[1].Author.IsDeleted);
        Assert.Equal("Deleted user", page.Items[1].Author.DisplayName);
        Assert.Null(page.Items[1].Author.ProfileImageUrl);
        Assert.Null(page.Items[2].Author.ProfileImageUrl);
    }

    // ---------- Paging ----------

    [Fact]
    public async Task Pages_follow_each_other_without_repeating_or_skipping_a_comment()
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);
        var comments = new List<Comment>();
        for (var minutes = 5; minutes >= 1; minutes--)
        {
            comments.Add(await SeedCommentAsync(post, author, $"c{minutes}", minutesAgo: minutes));
        }

        var first = await Service().GetAsync(post.Id, Paging(2), CancellationToken.None);
        var second = await Service().GetAsync(post.Id, Paging(2, first.NextCursor), CancellationToken.None);
        var third = await Service().GetAsync(post.Id, Paging(2, second.NextCursor), CancellationToken.None);

        Assert.Equal(comments.Take(2).Select(c => c.Id), Ids(first));
        Assert.Equal(comments.Skip(2).Take(2).Select(c => c.Id), Ids(second));
        Assert.Equal(comments.Skip(4).Select(c => c.Id), Ids(third));
        Assert.NotNull(first.NextCursor);
        Assert.NotNull(second.NextCursor);
        Assert.Null(third.NextCursor);
    }

    [Fact]
    public async Task A_page_that_ends_exactly_at_the_last_comment_has_no_cursor()
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);
        await SeedCommentAsync(post, author, minutesAgo: 3);
        await SeedCommentAsync(post, author, minutesAgo: 2);
        await SeedCommentAsync(post, author, minutesAgo: 1);

        var exact = await Service().GetAsync(post.Id, Paging(3), CancellationToken.None);
        var one = await Service().GetAsync(post.Id, Paging(1), CancellationToken.None);
        var more = await Service().GetAsync(post.Id, Paging(2), CancellationToken.None);

        Assert.Equal(3, exact.Items.Count);
        Assert.Null(exact.NextCursor);
        Assert.Single(one.Items);
        Assert.NotNull(one.NextCursor);
        Assert.NotNull(more.NextCursor);
    }

    [Fact]
    public async Task The_cursor_is_strictly_after_the_last_comment_of_the_previous_page()
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);
        var a = await SeedCommentAsync(post, author, minutesAgo: 3);
        var b = await SeedCommentAsync(post, author, minutesAgo: 2);

        var afterA = await Service().GetAsync(post.Id, Paging(cursor: new PageCursor(a.CreatedAt, a.Id).Encode()), CancellationToken.None);
        var afterB = await Service().GetAsync(post.Id, Paging(cursor: new PageCursor(b.CreatedAt, b.Id).Encode()), CancellationToken.None);

        Assert.Equal([b.Id], Ids(afterA));
        Assert.Empty(afterB.Items);
        Assert.Null(afterB.NextCursor);
    }

    [Fact]
    public async Task Comments_with_the_same_timestamp_have_a_stable_order_and_are_paged_completely()
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);
        var moment = Ago(5);
        for (var index = 0; index < 7; index++)
        {
            await SeedCommentAsync(post, author, $"same {index}", at: moment);
        }

        var expected = await Read().Comments.AsNoTracking()
            .Where(comment => comment.PostId == post.Id)
            .OrderBy(comment => comment.CreatedAt).ThenBy(comment => comment.Id)
            .Select(comment => comment.Id)
            .ToListAsync();

        var seen = new List<Guid>();
        string? cursor = null;
        var requests = 0;
        do
        {
            var page = await Service().GetAsync(post.Id, Paging(3, cursor), CancellationToken.None);
            seen.AddRange(Ids(page));
            cursor = page.NextCursor;
            requests++;
        }
        while (cursor is not null && requests < 10);

        Assert.Equal(3, requests);
        Assert.Equal(expected, seen);
        Assert.Equal(7, seen.Distinct().Count());

        // Asking again gives exactly the same order.
        var again = await Service().GetAsync(post.Id, Paging(50), CancellationToken.None);
        Assert.Equal(expected, Ids(again));
    }

    [Fact]
    public async Task A_comment_added_while_the_user_scrolls_appears_on_a_later_page_and_nothing_is_repeated()
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);
        var first = await SeedCommentAsync(post, author, minutesAgo: 10);
        var second = await SeedCommentAsync(post, author, minutesAgo: 9);

        var page1 = await Service().GetAsync(post.Id, Paging(1), CancellationToken.None);
        var late = await Service().AddAsync(author.Id, post.Id, Request("late"), CancellationToken.None);
        var page2 = await Service().GetAsync(post.Id, Paging(1, page1.NextCursor), CancellationToken.None);
        var page3 = await Service().GetAsync(post.Id, Paging(1, page2.NextCursor), CancellationToken.None);

        Assert.Equal([first.Id], Ids(page1));
        Assert.Equal([second.Id], Ids(page2));
        Assert.Equal([late.Id], Ids(page3));
        Assert.Null(page3.NextCursor);
    }

    [Fact]
    public async Task A_cursor_from_another_post_does_not_leak_or_break_anything()
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);
        var other = await SeedPostAsync(author);
        await SeedCommentAsync(post, author, minutesAgo: 5);
        var inOther = await SeedCommentAsync(other, author, minutesAgo: 4);

        // The position is just (time, id): the post filter still applies.
        var page = await Service().GetAsync(
            post.Id, Paging(cursor: new PageCursor(Ago(10), Guid.Empty).Encode()), CancellationToken.None);

        Assert.DoesNotContain(inOther.Id, Ids(page));
        Assert.Single(page.Items);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(51)]
    public async Task A_limit_outside_1_to_50_is_a_bad_request(int limit)
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);

        await Assert.ThrowsAsync<BadRequestException>(
            () => Service().GetAsync(post.Id, Paging(limit), CancellationToken.None));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    public async Task The_limits_1_and_50_are_accepted(int limit)
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);

        var page = await Service().GetAsync(post.Id, Paging(limit), CancellationToken.None);

        Assert.Empty(page.Items);
    }

    [Theory]
    [InlineData("AAAA")]
    [InlineData("not a cursor!")]
    public async Task An_invalid_cursor_is_a_bad_request(string cursor)
    {
        var author = await NewUserAsync();
        var post = await SeedPostAsync(author);

        await Assert.ThrowsAsync<BadRequestException>(
            () => Service().GetAsync(post.Id, Paging(cursor: cursor), CancellationToken.None));
    }

    [Fact]
    public async Task A_missing_paging_object_is_rejected()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => Service().GetAsync(Guid.NewGuid(), null!, CancellationToken.None));
    }

    // ---------- Queries ----------

    [Fact]
    public async Task A_page_of_comments_by_many_authors_costs_two_queries_and_tracks_nothing()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        for (var index = 0; index < 10; index++)
        {
            var commenter = await NewUserAsync($"Person {index}", photo: $"p{index}.jpg");
            await SeedCommentAsync(post, commenter, minutesAgo: 20 - index);
        }

        var counter = new QueryCounter();
        var context = NewContext(counter);
        var service = new CommentService(
            context, new PostMapper(_blobs, Options.Create(new StorageOptions())), _time, NullLogger<CommentService>.Instance);

        var page = await service.GetAsync(post.Id, Paging(), CancellationToken.None);

        Assert.Equal(10, page.Items.Count);
        Assert.Equal(10, page.Items.Select(item => item.Author.Id).Distinct().Count());
        Assert.Equal(2, counter.Count); // does the post exist + the comments with their authors
        Assert.Empty(context.ChangeTracker.Entries());
    }

    // =====================================================================================
    // Adding
    // =====================================================================================

    [Fact]
    public async Task Adding_a_comment_stores_it_for_the_authenticated_user_and_returns_the_dto()
    {
        var owner = await NewUserAsync();
        var me = await NewUserAsync("Ana", photo: "ana.jpg");
        var post = await SeedPostAsync(owner);

        var dto = await Service().AddAsync(me.Id, post.Id, Request("I saw him near the park"), CancellationToken.None);

        Assert.NotEqual(Guid.Empty, dto.Id);
        Assert.Equal(post.Id, dto.PostId);
        Assert.Equal("I saw him near the park", dto.Text);
        Assert.Equal(_time.Now, dto.CreatedAt);
        Assert.Equal(me.Id, dto.Author.Id);
        Assert.Equal("Ana", dto.Author.DisplayName);
        Assert.Equal("https://blobs.test/ProfileImages/ana.jpg", dto.Author.ProfileImageUrl);
        Assert.False(dto.Author.IsDeleted);

        var stored = await Read().Comments.AsNoTracking().SingleAsync();
        Assert.Equal(dto.Id, stored.Id);
        Assert.Equal(me.Id, stored.AuthorId);
        Assert.Equal(post.Id, stored.PostId);
        Assert.Equal("I saw him near the park", stored.Text);
        Assert.Equal(_time.Now, stored.CreatedAt);
    }

    [Fact]
    public async Task The_author_of_a_comment_is_the_user_passed_in_not_the_post_author()
    {
        var owner = await NewUserAsync("Owner");
        var stranger = await NewUserAsync("Stranger");
        var post = await SeedPostAsync(owner);

        var dto = await Service().AddAsync(stranger.Id, post.Id, Request("Hello"), CancellationToken.None);

        Assert.Equal(stranger.Id, dto.Author.Id);
        Assert.Equal(stranger.Id, (await Read().Comments.AsNoTracking().SingleAsync()).AuthorId);
    }

    [Fact]
    public void The_request_has_no_member_that_could_carry_a_user_id()
    {
        var members = typeof(CreateCommentRequestDto)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .ToList();

        Assert.Equal([nameof(CreateCommentRequestDto.Text)], members);
    }

    [Fact]
    public async Task Surrounding_whitespace_is_trimmed_before_the_text_is_stored()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);

        var dto = await Service().AddAsync(owner.Id, post.Id, Request("  \n Found him!  \t"), CancellationToken.None);

        Assert.Equal("Found him!", dto.Text);
        Assert.Equal("Found him!", (await Read().Comments.AsNoTracking().SingleAsync()).Text);
    }

    [Fact]
    public async Task Inner_line_breaks_and_unicode_text_are_kept()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        const string text = "Salut!\nL-am văzut lângă școală 🐕";

        var dto = await Service().AddAsync(owner.Id, post.Id, Request(text), CancellationToken.None);

        Assert.Equal(text, dto.Text);
        Assert.Equal(text, (await Read().Comments.AsNoTracking().SingleAsync()).Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n ")]
    public async Task A_missing_or_blank_text_is_a_bad_request_and_stores_nothing(string? text)
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);

        await Assert.ThrowsAsync<BadRequestException>(
            () => Service().AddAsync(owner.Id, post.Id, Request(text), CancellationToken.None));

        Assert.Equal(0, await CountCommentsAsync(post.Id));
    }

    [Fact]
    public async Task A_text_of_exactly_the_maximum_length_is_accepted_and_one_more_character_is_not()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        var max = new string('a', ValidationLimits.CommentText);

        var dto = await Service().AddAsync(owner.Id, post.Id, Request(max), CancellationToken.None);
        var tooLong = await Assert.ThrowsAsync<BadRequestException>(
            () => Service().AddAsync(owner.Id, post.Id, Request(max + "a"), CancellationToken.None));

        Assert.Equal(500, ValidationLimits.CommentText);
        Assert.Equal(max, dto.Text);
        Assert.Contains("500", tooLong.Message);
        Assert.Equal(1, await CountCommentsAsync(post.Id));
    }

    [Fact]
    public async Task The_length_limit_applies_to_the_trimmed_text()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        var padded = "  " + new string('a', ValidationLimits.CommentText) + "  ";

        var dto = await Service().AddAsync(owner.Id, post.Id, Request(padded), CancellationToken.None);

        Assert.Equal(ValidationLimits.CommentText, dto.Text.Length);
    }

    [Fact]
    public async Task Adding_to_a_missing_post_is_not_found_whatever_the_text_is()
    {
        var me = await NewUserAsync();

        await Assert.ThrowsAsync<NotFoundException>(
            () => Service().AddAsync(me.Id, Guid.NewGuid(), Request("Hello"), CancellationToken.None));
        await Assert.ThrowsAsync<NotFoundException>(
            () => Service().AddAsync(me.Id, Guid.NewGuid(), Request(""), CancellationToken.None));

        Assert.Equal(0, await Read().Comments.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task A_resolved_post_still_accepts_comments()
    {
        // Nothing in the contract or the mobile app closes the comments of a resolved post, so none is invented.
        var owner = await NewUserAsync();
        var me = await NewUserAsync();
        var post = await SeedPostAsync(owner, Resolved);

        var dto = await Service().AddAsync(me.Id, post.Id, Request("Glad he is home"), CancellationToken.None);

        Assert.Equal("Glad he is home", dto.Text);
        Assert.Equal(1, await CountCommentsAsync(post.Id));
    }

    [Fact]
    public async Task The_author_of_the_post_can_comment_on_it_too()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);

        var dto = await Service().AddAsync(owner.Id, post.Id, Request("Update: still missing"), CancellationToken.None);

        Assert.Equal(owner.Id, dto.Author.Id);
    }

    [Fact]
    public async Task An_unknown_user_cannot_comment()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);

        await Assert.ThrowsAsync<UnauthorizedException>(
            () => Service().AddAsync(Guid.NewGuid(), post.Id, Request("Hello"), CancellationToken.None));

        Assert.Equal(0, await CountCommentsAsync(post.Id));
    }

    [Fact]
    public async Task Each_call_adds_a_new_comment_and_they_are_listed_in_the_order_they_were_added()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);

        var first = await Service().AddAsync(owner.Id, post.Id, Request("same text"), CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(5));
        var second = await Service().AddAsync(owner.Id, post.Id, Request("same text"), CancellationToken.None);

        var page = await Service().GetAsync(post.Id, Paging(), CancellationToken.None);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal([first.Id, second.Id], Ids(page));
    }

    [Fact]
    public async Task A_missing_request_is_rejected()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => Service().AddAsync(Guid.NewGuid(), Guid.NewGuid(), null!, CancellationToken.None));
    }

    [Fact]
    public async Task A_post_that_disappears_during_the_insert_is_not_found_and_leaves_no_comment()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);

        var vanishing = new BeforeFirstSave(async () =>
        {
            await using var other = database.NewContext();
            await other.Posts.Where(candidate => candidate.Id == post.Id).ExecuteDeleteAsync();
        });

        await Assert.ThrowsAsync<NotFoundException>(
            () => Service(vanishing).AddAsync(owner.Id, post.Id, Request("Too late"), CancellationToken.None));

        Assert.Equal(0, await Read().Comments.AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task Adding_a_comment_changes_the_comment_count_of_the_post_details()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        await SeedCommentAsync(post, owner);

        var posts = new PostService(
            NewContext(), new PostMapper(_blobs, Options.Create(new StorageOptions())), _time, NullLogger<PostService>.Instance);
        Assert.Equal(1, (await posts.GetDetailsAsync(owner.Id, post.Id, CancellationToken.None)).CommentCount);

        await Service().AddAsync(owner.Id, post.Id, Request("Another"), CancellationToken.None);

        Assert.Equal(2, (await posts.GetDetailsAsync(owner.Id, post.Id, CancellationToken.None)).CommentCount);
    }

    // =====================================================================================
    // Cancellation
    // =====================================================================================

    [Fact]
    public async Task A_cancelled_token_cancels_listing_and_adding_and_stores_nothing()
    {
        var owner = await NewUserAsync();
        var post = await SeedPostAsync(owner);
        var token = Cancelled();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().GetAsync(post.Id, Paging(), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Service().AddAsync(owner.Id, post.Id, Request("Hello"), token));

        Assert.Equal(0, await CountCommentsAsync(post.Id));
    }
}
