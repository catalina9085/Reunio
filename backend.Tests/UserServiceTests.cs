using System.Data.Common;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Users;
using Reunio.Api.Integrations.Storage;
using Reunio.Api.Models;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;
using Reunio.Api.Services;
using Reunio.Api.Services.Mapping;

namespace Reunio.Api.Tests;

/// <summary>
/// DIRECT SERVICE TESTS: the real UserService, PostMapper and EF Core on a temporary LocalDB database, called
/// without HTTP. Status codes and JSON are covered by UsersHttpTests. Only blob bytes are faked (no Azure, no disk).
/// </summary>
public sealed class UserServiceTests(DatabaseFixture database) : IClassFixture<DatabaseFixture>, IAsyncLifetime
{
    private const string OldPhoto = "profiles/seed/old.jpg";

    private readonly TestTime _time = new();
    private readonly FakeBlobStorage _blobs = new();
    private readonly List<ReunioDbContext> _contexts = [];

    public async Task InitializeAsync()
    {
        await using var db = database.NewContext();
        await db.Notifications.ExecuteDeleteAsync();
        await db.SavedPosts.ExecuteDeleteAsync();
        await db.PostReports.ExecuteDeleteAsync();
        await db.Comments.ExecuteDeleteAsync();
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

    private (UserService Service, ReunioDbContext Context) Open(
        IReadOnlyList<IInterceptor>? interceptors = null,
        IBlobStorageService? blobs = null,
        StorageOptions? storage = null)
    {
        var context = NewContext(interceptors?.ToArray() ?? []);
        var storageService = blobs ?? _blobs;
        var options = Options.Create(storage ?? new StorageOptions());
        var service = new UserService(
            context,
            new PostMapper(storageService, options),
            storageService,
            options,
            _time,
            NullLogger<UserService>.Instance);
        return (service, context);
    }

    private UserService Service(
        IReadOnlyList<IInterceptor>? interceptors = null,
        IBlobStorageService? blobs = null,
        StorageOptions? storage = null) =>
        Open(interceptors, blobs, storage).Service;

    private async Task<User> NewUserAsync(string name = "Ana Popescu", Action<User>? configure = null)
    {
        var user = new User
        {
            ExternalUserId = $"ext-{Guid.NewGuid():N}",
            DisplayName = name,
            CreatedAt = _time.Now,
        };
        configure?.Invoke(user);

        await using var db = database.NewContext();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<User> ReloadAsync(Guid id)
    {
        await using var db = database.NewContext();
        return await db.Users.AsNoTracking().SingleAsync(user => user.Id == id);
    }

    private async Task<Post> SeedPostAsync(User author)
    {
        var post = new Post
        {
            AuthorId = author.Id,
            Type = PostType.Lost,
            Species = AnimalSpecies.Dog,
            AnimalName = "Rex",
            Latitude = 44.4,
            Longitude = 26.1,
            IncidentAt = _time.Now.AddDays(-1),
            CreatedAt = _time.Now,
            UpdatedAt = _time.Now,
        };

        await using var db = database.NewContext();
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        return post;
    }

    private void Remember(string blobName, byte[] bytes) => _blobs.Blobs[blobName] = bytes;

    private static UpdateProfileRequestDto Rename(string displayName, bool removeProfileImage = false) => new()
    {
        DisplayName = displayName,
        RemoveProfileImage = removeProfileImage,
    };

    private static NotificationPreferencesDto Preferences(bool matches, bool updates, bool activity) => new()
    {
        PossibleMatches = matches,
        ReportUpdates = updates,
        Activity = activity,
    };

    private static bool UploadedFor(FakeBlobStorage blobs, Guid userId) =>
        blobs.Blobs.Keys.Any(key => key.StartsWith($"profiles/{userId:N}/", StringComparison.Ordinal));

    private static CancellationToken Cancelled()
    {
        var source = new CancellationTokenSource();
        source.Cancel();
        return source.Token;
    }

    // =====================================================================================
    // Profile retrieval
    // =====================================================================================

    [Fact]
    public async Task The_profile_returns_the_owners_name_email_photo_and_preferences()
    {
        var user = await NewUserAsync(configure: user =>
        {
            user.Email = "ana@example.com";
            user.ProfileImageBlobName = OldPhoto;
            user.NotifyPossibleMatches = false;
            user.NotifyReportUpdates = true;
            user.NotifyActivity = false;
        });
        Remember(OldPhoto, TestFiles.Jpeg(1));

        var profile = await Service().GetProfileAsync(user.Id, CancellationToken.None);

        Assert.Equal(user.Id, profile.Id);
        Assert.Equal("Ana Popescu", profile.DisplayName);
        Assert.Equal("ana@example.com", profile.Email);
        Assert.Equal($"https://blobs.test/ProfileImages/{OldPhoto}", profile.ProfileImageUrl);
        Assert.False(profile.NotificationPreferences.PossibleMatches);
        Assert.True(profile.NotificationPreferences.ReportUpdates);
        Assert.False(profile.NotificationPreferences.Activity);

        var json = JsonSerializer.Serialize(profile, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("externalUserId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("profileImageBlobName", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("deletedAt", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_profile_without_an_email_or_a_photo_returns_nulls_and_the_default_preferences()
    {
        var user = await NewUserAsync();

        var profile = await Service().GetProfileAsync(user.Id, CancellationToken.None);

        Assert.Null(profile.Email);
        Assert.Null(profile.ProfileImageUrl);
        Assert.True(profile.NotificationPreferences.PossibleMatches);
        Assert.True(profile.NotificationPreferences.ReportUpdates);
        Assert.True(profile.NotificationPreferences.Activity);
    }

    [Fact]
    public async Task Reading_one_profile_does_not_reveal_another_users_email()
    {
        var ana = await NewUserAsync("Ana", user => user.Email = "ana@example.com");
        var mihai = await NewUserAsync("Mihai", user => user.Email = "mihai@example.com");

        var profile = await Service().GetProfileAsync(ana.Id, CancellationToken.None);

        Assert.Equal(ana.Id, profile.Id);
        Assert.Equal("ana@example.com", profile.Email);
        Assert.DoesNotContain("mihai", profile.Email, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Mihai", (await ReloadAsync(mihai.Id)).DisplayName);
    }

    [Fact]
    public async Task A_missing_user_has_no_profile()
    {
        var exception = await Assert.ThrowsAsync<NotFoundException>(
            () => Service().GetProfileAsync(Guid.NewGuid(), CancellationToken.None));

        Assert.Equal("The user was not found.", exception.Message);
    }

    [Fact]
    public async Task An_empty_user_id_has_no_profile()
    {
        await Assert.ThrowsAsync<NotFoundException>(
            () => Service().GetProfileAsync(Guid.Empty, CancellationToken.None));
    }

    [Fact]
    public async Task A_deleted_account_is_refused_with_the_same_error_sign_in_uses()
    {
        var user = await NewUserAsync(configure: user => user.Email = "ana@example.com");
        await using (var db = database.NewContext())
        {
            var row = await db.Users.SingleAsync(candidate => candidate.Id == user.Id);
            row.DeletedAt = _time.Now;
            await db.SaveChangesAsync();
        }

        var profileError = await Assert.ThrowsAsync<ForbiddenException>(
            () => Service().GetProfileAsync(user.Id, CancellationToken.None));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("oid", user.ExternalUserId)], authenticationType: "Test"));
        await using var signInDb = database.NewContext();
        var current = new CurrentUserService(
            new StubAccessor(new DefaultHttpContext { User = principal }),
            signInDb,
            _time,
            NullLogger<CurrentUserService>.Instance);
        var signInError = await Assert.ThrowsAsync<ForbiddenException>(
            () => current.GetUserIdAsync(CancellationToken.None));

        Assert.Equal(signInError.Message, profileError.Message);
        Assert.Equal("This account has been deleted.", profileError.Message);

        var stored = await ReloadAsync(user.Id);
        Assert.Equal("ana@example.com", stored.Email);
        Assert.Equal(user.ExternalUserId, stored.ExternalUserId);
    }

    [Fact]
    public async Task Reading_a_profile_is_one_query_and_does_not_track_or_load_posts()
    {
        var user = await NewUserAsync(configure: user => user.Email = "ana@example.com");
        await SeedPostAsync(user);
        await SeedPostAsync(user);
        var counter = new CommandCounter();
        var (service, context) = Open(interceptors: [counter]);

        await service.GetProfileAsync(user.Id, CancellationToken.None);

        Assert.Empty(context.ChangeTracker.Entries());
        var sql = Assert.Single(counter.Commands);
        Assert.Contains("[Users]", sql, StringComparison.OrdinalIgnoreCase);
        AssertNoPrivateGraphs(counter);
    }

    // =====================================================================================
    // Profile updates
    // =====================================================================================

    [Theory]
    [InlineData("Ab", "Ab")]
    [InlineData("  Ana Popescu  ", "Ana Popescu")]
    [InlineData("Ana  Maria", "Ana  Maria")]
    [InlineData("猫咪", "猫咪")]
    [InlineData("🐱", "🐱")]
    public async Task A_valid_display_name_is_trimmed_and_stored(string submitted, string stored)
    {
        var externalId = $"oid-{Guid.NewGuid():N}";
        var user = await NewUserAsync(configure: user =>
        {
            user.Email = "ana@example.com";
            user.ExternalUserId = externalId;
            user.NotifyPossibleMatches = false;
            user.NotifyActivity = false;
        });
        var createdAt = user.CreatedAt;

        var profile = await Service().UpdateProfileAsync(user.Id, Rename(submitted), null, CancellationToken.None);

        Assert.Equal(stored, profile.DisplayName);
        Assert.Equal("ana@example.com", profile.Email);
        Assert.False(profile.NotificationPreferences.PossibleMatches);
        Assert.True(profile.NotificationPreferences.ReportUpdates);
        Assert.False(profile.NotificationPreferences.Activity);

        var row = await ReloadAsync(user.Id);
        Assert.Equal(stored, row.DisplayName);
        Assert.Equal(externalId, row.ExternalUserId);
        Assert.Equal("ana@example.com", row.Email);
        Assert.Equal(createdAt, row.CreatedAt);
        Assert.Null(row.DeletedAt);
        Assert.False(row.NotifyPossibleMatches);
        Assert.True(row.NotifyReportUpdates);
        Assert.False(row.NotifyActivity);
        Assert.False(UploadedFor(_blobs, user.Id));
    }

    [Fact]
    public async Task The_longest_accepted_display_name_is_stored_and_one_character_more_is_rejected()
    {
        var user = await NewUserAsync();
        var longest = new string('a', ValidationLimits.DisplayName);

        var profile = await Service().UpdateProfileAsync(user.Id, Rename(longest), null, CancellationToken.None);
        Assert.Equal(longest, profile.DisplayName);

        var tooLong = longest + "b";
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => Service().UpdateProfileAsync(user.Id, Rename(tooLong), null, CancellationToken.None));

        Assert.Contains("between 2 and 100", exception.Message);
        Assert.Equal(longest, (await ReloadAsync(user.Id)).DisplayName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData("  A  ")]
    public async Task A_display_name_outside_the_length_limits_is_rejected(string? submitted)
    {
        var user = await NewUserAsync();

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => Service().UpdateProfileAsync(user.Id, Rename(submitted!), null, CancellationToken.None));

        Assert.Contains("between 2 and 100", exception.Message);
        Assert.Equal("Ana Popescu", (await ReloadAsync(user.Id)).DisplayName);
    }

    [Fact]
    public async Task A_display_name_with_a_control_character_or_a_broken_surrogate_is_rejected()
    {
        var user = await NewUserAsync();

        var control = await Assert.ThrowsAsync<BadRequestException>(
            () => Service().UpdateProfileAsync(user.Id, Rename("Ana\nMaria"), null, CancellationToken.None));
        var broken = await Assert.ThrowsAsync<BadRequestException>(
            () => Service().UpdateProfileAsync(user.Id, Rename("A\uD800"), null, CancellationToken.None));

        Assert.Equal("The display name contains characters that are not allowed.", control.Message);
        Assert.Equal(control.Message, broken.Message);
        Assert.Equal("Ana Popescu", (await ReloadAsync(user.Id)).DisplayName);
    }

    [Fact]
    public async Task A_profile_update_requires_a_request()
    {
        var user = await NewUserAsync();

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => Service().UpdateProfileAsync(user.Id, null!, null, CancellationToken.None));
    }

    [Theory]
    [InlineData("jpeg")]
    [InlineData("png")]
    [InlineData("webp")]
    public async Task A_real_image_replaces_the_profile_photo_and_leaves_identity_fields_alone(string kind)
    {
        var (bytes, extension) = kind switch
        {
            "png" => (TestFiles.Png(2), ".png"),
            "webp" => (TestFiles.WebP(3), ".webp"),
            _ => (TestFiles.Jpeg(1), ".jpg"),
        };
        var externalId = $"oid-{Guid.NewGuid():N}";
        var user = await NewUserAsync(configure: user =>
        {
            user.Email = "ana@example.com";
            user.ExternalUserId = externalId;
            user.ProfileImageBlobName = OldPhoto;
            user.NotifyReportUpdates = false;
        });
        Remember(OldPhoto, TestFiles.Jpeg(9));

        // The client file name and content type are not trusted: JPEG/PNG/WebP is decided from the bytes.
        var file = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "profileImage", "../../windows/evil.txt")
        {
            Headers = new HeaderDictionary(),
        };

        var profile = await Service().UpdateProfileAsync(user.Id, Rename("Maria"), file, CancellationToken.None);

        var row = await ReloadAsync(user.Id);
        Assert.Equal("Maria", row.DisplayName);
        Assert.Equal(externalId, row.ExternalUserId);
        Assert.Equal("ana@example.com", row.Email);
        Assert.False(row.NotifyReportUpdates);
        Assert.NotNull(row.ProfileImageBlobName);
        Assert.StartsWith($"profiles/{user.Id:N}/", row.ProfileImageBlobName, StringComparison.Ordinal);
        Assert.EndsWith(extension, row.ProfileImageBlobName, StringComparison.Ordinal);
        Assert.DoesNotContain("..", row.ProfileImageBlobName, StringComparison.Ordinal);
        Assert.Equal($"https://blobs.test/ProfileImages/{row.ProfileImageBlobName}", profile.ProfileImageUrl);
        Assert.Equal(await TestFiles.SanitizedAsync(bytes), _blobs.Blobs[row.ProfileImageBlobName]);
        Assert.False(_blobs.Blobs.ContainsKey(OldPhoto));
    }

    [Fact]
    public async Task A_profile_photo_is_sanitized_once_and_loses_its_gps_metadata()
    {
        var user = await NewUserAsync();
        var original = TestImageMetadata.WithGps(TestFiles.Jpeg(6));
        var upload = new OneShotFormFile(original, fileName: "camera.jpg", contentType: "application/octet-stream");

        var profile = await Service().UpdateProfileAsync(user.Id, Rename("Maria"), upload, CancellationToken.None);

        var row = await ReloadAsync(user.Id);
        Assert.NotNull(profile.ProfileImageUrl);
        Assert.EndsWith(".jpg", row.ProfileImageBlobName, StringComparison.Ordinal);
        var stored = _blobs.Blobs[row.ProfileImageBlobName!];
        Assert.Equal(await TestFiles.SanitizedAsync(original), stored);
        Assert.True(stored.AsSpan().IndexOf("Exif\0\0"u8) < 0);
    }

    [Fact]
    public async Task Removing_the_profile_photo_clears_the_name_and_deletes_the_blob()
    {
        var user = await NewUserAsync(configure: user => user.ProfileImageBlobName = OldPhoto);
        Remember(OldPhoto, TestFiles.Jpeg(1));

        var profile = await Service().UpdateProfileAsync(
            user.Id, Rename("Ana Popescu", removeProfileImage: true), null, CancellationToken.None);

        Assert.Null(profile.ProfileImageUrl);
        Assert.Null((await ReloadAsync(user.Id)).ProfileImageBlobName);
        Assert.False(_blobs.Blobs.ContainsKey(OldPhoto));
    }

    [Fact]
    public async Task Removing_a_photo_that_is_not_there_keeps_the_profile_without_one()
    {
        var user = await NewUserAsync();

        var profile = await Service().UpdateProfileAsync(
            user.Id, Rename("Maria"), null, CancellationToken.None);

        Assert.Equal("Maria", profile.DisplayName);
        Assert.Null(profile.ProfileImageUrl);
        Assert.Null((await ReloadAsync(user.Id)).ProfileImageBlobName);
    }

    [Fact]
    public async Task A_new_photo_and_a_removal_together_change_nothing()
    {
        var user = await NewUserAsync(configure: user => user.ProfileImageBlobName = OldPhoto);
        Remember(OldPhoto, TestFiles.Jpeg(1));

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => Service().UpdateProfileAsync(
            user.Id,
            Rename("Maria", removeProfileImage: true),
            TestFiles.File(TestFiles.Jpeg(2)),
            CancellationToken.None));

        Assert.Equal("A profile photo upload cannot include removal of the current photo.", exception.Message);
        var row = await ReloadAsync(user.Id);
        Assert.Equal("Ana Popescu", row.DisplayName);
        Assert.Equal(OldPhoto, row.ProfileImageBlobName);
        Assert.True(_blobs.Blobs.ContainsKey(OldPhoto));
        Assert.False(UploadedFor(_blobs, user.Id));
    }

    [Fact]
    public async Task An_empty_or_non_image_or_oversized_file_is_rejected_and_not_stored()
    {
        var user = await NewUserAsync(configure: user => user.ProfileImageBlobName = OldPhoto);
        Remember(OldPhoto, TestFiles.Jpeg(1));
        var empty = new FormFile(new MemoryStream(), 0, 0, "profileImage", "empty.jpg");
        var text = new FormFile(new MemoryStream("hello"u8.ToArray()), 0, 5, "profileImage", "notes.jpg");
        var huge = new FormFile(new MemoryStream(TestFiles.Jpeg(1)), 0, (8 * 1024 * 1024) + 1, "profileImage", "big.jpg");

        var emptyError = await Assert.ThrowsAsync<BadRequestException>(
            () => Service().UpdateProfileAsync(user.Id, Rename("Maria"), empty, CancellationToken.None));
        var typeError = await Assert.ThrowsAsync<BadRequestException>(
            () => Service().UpdateProfileAsync(user.Id, Rename("Maria"), text, CancellationToken.None));
        var sizeError = await Assert.ThrowsAsync<BadRequestException>(
            () => Service().UpdateProfileAsync(user.Id, Rename("Maria"), huge, CancellationToken.None));

        Assert.Contains("between 1 byte and 8 MB", emptyError.Message);
        Assert.Contains("JPEG, PNG or WebP", typeError.Message);
        Assert.Contains("between 1 byte and 8 MB", sizeError.Message);
        var row = await ReloadAsync(user.Id);
        Assert.Equal("Ana Popescu", row.DisplayName);
        Assert.Equal(OldPhoto, row.ProfileImageBlobName);
        Assert.False(UploadedFor(_blobs, user.Id));
    }

    [Fact]
    public async Task A_storage_failure_while_uploading_leaves_the_previous_photo_in_place()
    {
        var user = await NewUserAsync(configure: user => user.ProfileImageBlobName = OldPhoto);
        var blobs = new FakeBlobStorage { FailUploads = true };
        blobs.Blobs[OldPhoto] = TestFiles.Jpeg(1);

        var exception = await Assert.ThrowsAsync<DependencyFailureException>(() => Service(blobs: blobs).UpdateProfileAsync(
            user.Id, Rename("Maria"), TestFiles.File(TestFiles.Jpeg(2)), CancellationToken.None));

        Assert.Contains("could not be saved", exception.Message);
        var row = await ReloadAsync(user.Id);
        Assert.Equal("Ana Popescu", row.DisplayName);
        Assert.Equal(OldPhoto, row.ProfileImageBlobName);
        Assert.False(UploadedFor(blobs, user.Id));
        Assert.True(blobs.Blobs.ContainsKey(OldPhoto));
    }

    [Fact]
    public async Task A_failed_save_does_not_keep_the_new_photo_or_change_the_row()
    {
        var user = await NewUserAsync(configure: user => user.ProfileImageBlobName = OldPhoto);
        var blobs = new FakeBlobStorage();
        blobs.Blobs[OldPhoto] = TestFiles.Jpeg(1);

        var exception = await Assert.ThrowsAsync<IOException>(() =>
            Service(interceptors: [new FailSaveChanges()], blobs: blobs).UpdateProfileAsync(
                user.Id, Rename("Maria"), TestFiles.File(TestFiles.Jpeg(2)), CancellationToken.None));

        Assert.Equal("Simulated SQL outage.", exception.Message);
        var row = await ReloadAsync(user.Id);
        Assert.Equal("Ana Popescu", row.DisplayName);
        Assert.Equal(OldPhoto, row.ProfileImageBlobName);
        Assert.True(blobs.Blobs.ContainsKey(OldPhoto));
        Assert.False(UploadedFor(blobs, user.Id));
    }

    [Fact]
    public async Task A_storage_failure_while_deleting_the_old_photo_still_keeps_the_new_profile()
    {
        var user = await NewUserAsync(configure: user => user.ProfileImageBlobName = OldPhoto);
        var blobs = new FakeBlobStorage();
        blobs.Blobs[OldPhoto] = TestFiles.Jpeg(1);
        var storage = new DeleteFailingStorage(blobs);

        var profile = await Service(blobs: storage).UpdateProfileAsync(
            user.Id, Rename("Maria"), TestFiles.File(TestFiles.Jpeg(4)), CancellationToken.None);

        var row = await ReloadAsync(user.Id);
        Assert.Equal("Maria", profile.DisplayName);
        Assert.NotNull(row.ProfileImageBlobName);
        Assert.NotEqual(OldPhoto, row.ProfileImageBlobName);
        Assert.True(blobs.Blobs.ContainsKey(row.ProfileImageBlobName));
        Assert.True(blobs.Blobs.ContainsKey(OldPhoto)); // the delete was best effort
    }

    [Fact]
    public async Task Updating_one_user_does_not_change_another()
    {
        var ana = await NewUserAsync("Ana", user => user.Email = "ana@example.com");
        var mihaiId = $"oid-{Guid.NewGuid():N}";
        var mihai = await NewUserAsync("Mihai", user =>
        {
            user.Email = "mihai@example.com";
            user.ExternalUserId = mihaiId;
            user.NotifyActivity = false;
        });

        await Service().UpdateProfileAsync(ana.Id, Rename("Ana Maria"), TestFiles.File(TestFiles.Jpeg(1)), CancellationToken.None);

        var row = await ReloadAsync(mihai.Id);
        Assert.Equal("Mihai", row.DisplayName);
        Assert.Equal("mihai@example.com", row.Email);
        Assert.Equal(mihaiId, row.ExternalUserId);
        Assert.Null(row.ProfileImageBlobName);
        Assert.False(row.NotifyActivity);
        Assert.False(UploadedFor(_blobs, mihai.Id));
    }

    [Fact]
    public async Task A_missing_or_deleted_user_cannot_be_edited()
    {
        var deleted = await NewUserAsync(configure: user => user.Anonymize(_time.Now));

        await Assert.ThrowsAsync<NotFoundException>(() =>
            Service().UpdateProfileAsync(Guid.NewGuid(), Rename("Maria"), null, CancellationToken.None));
        var forbidden = await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service().UpdateProfileAsync(deleted.Id, Rename("Maria"), TestFiles.File(TestFiles.Jpeg(1)), CancellationToken.None));

        Assert.Equal("This account has been deleted.", forbidden.Message);
        var row = await ReloadAsync(deleted.Id);
        Assert.Equal("Deleted user", row.DisplayName);
        Assert.Equal($"deleted:{deleted.Id:N}", row.ExternalUserId);
        Assert.Null(row.Email);
        Assert.False(UploadedFor(_blobs, deleted.Id));
    }

    [Fact]
    public async Task Updating_the_name_is_one_read_and_one_write_and_does_not_load_posts()
    {
        var user = await NewUserAsync();
        await SeedPostAsync(user);
        await SeedPostAsync(user);
        var counter = new CommandCounter();

        await Service(interceptors: [counter]).UpdateProfileAsync(user.Id, Rename("Maria"), null, CancellationToken.None);

        Assert.Equal(2, counter.Commands.Count);
        Assert.Contains(counter.Commands, sql => sql.Contains("SELECT", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(counter.Commands, sql => sql.Contains("UPDATE", StringComparison.OrdinalIgnoreCase));
        AssertNoPrivateGraphs(counter);
    }

    // =====================================================================================
    // Notification preferences
    // =====================================================================================

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public async Task Notification_preferences_are_replaced_and_nothing_else_changes(
        bool matches, bool updates, bool activity)
    {
        var externalId = $"oid-{Guid.NewGuid():N}";
        var user = await NewUserAsync(configure: user =>
        {
            user.Email = "ana@example.com";
            user.ExternalUserId = externalId;
            user.ProfileImageBlobName = OldPhoto;
            user.NotifyPossibleMatches = true;
            user.NotifyReportUpdates = true;
            user.NotifyActivity = true;
        });

        var saved = await Service().UpdateNotificationPreferencesAsync(
            user.Id, Preferences(matches, updates, activity), CancellationToken.None);

        Assert.Equal(matches, saved.PossibleMatches);
        Assert.Equal(updates, saved.ReportUpdates);
        Assert.Equal(activity, saved.Activity);

        var row = await ReloadAsync(user.Id);
        Assert.Equal(matches, row.NotifyPossibleMatches);
        Assert.Equal(updates, row.NotifyReportUpdates);
        Assert.Equal(activity, row.NotifyActivity);
        Assert.Equal("Ana Popescu", row.DisplayName);
        Assert.Equal("ana@example.com", row.Email);
        Assert.Equal(externalId, row.ExternalUserId);
        Assert.Equal(OldPhoto, row.ProfileImageBlobName);
        Assert.Equal(user.CreatedAt, row.CreatedAt);
        Assert.Null(row.DeletedAt);

        var profile = await Service().GetProfileAsync(user.Id, CancellationToken.None);
        Assert.Equal(matches, profile.NotificationPreferences.PossibleMatches);
        Assert.Equal(updates, profile.NotificationPreferences.ReportUpdates);
        Assert.Equal(activity, profile.NotificationPreferences.Activity);
    }

    [Fact]
    public async Task Preference_updates_require_a_request_and_do_not_cross_users()
    {
        var ana = await NewUserAsync("Ana");
        var mihai = await NewUserAsync("Mihai", user => user.NotifyActivity = true);

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => Service().UpdateNotificationPreferencesAsync(ana.Id, null!, CancellationToken.None));
        await Service().UpdateNotificationPreferencesAsync(ana.Id, Preferences(false, false, false), CancellationToken.None);

        var row = await ReloadAsync(mihai.Id);
        Assert.True(row.NotifyPossibleMatches);
        Assert.True(row.NotifyReportUpdates);
        Assert.True(row.NotifyActivity);
        Assert.Equal("Mihai", row.DisplayName);
    }

    [Fact]
    public async Task A_missing_or_deleted_user_cannot_change_preferences()
    {
        var deleted = await NewUserAsync(configure: user => user.Anonymize(_time.Now));

        await Assert.ThrowsAsync<NotFoundException>(() =>
            Service().UpdateNotificationPreferencesAsync(Guid.NewGuid(), Preferences(false, false, false), CancellationToken.None));
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            Service().UpdateNotificationPreferencesAsync(deleted.Id, Preferences(true, true, true), CancellationToken.None));

        var row = await ReloadAsync(deleted.Id);
        Assert.False(row.NotifyPossibleMatches);
        Assert.False(row.NotifyReportUpdates);
        Assert.False(row.NotifyActivity);
    }

    // =====================================================================================
    // Account deletion
    // =====================================================================================

    [Fact]
    public async Task Deleting_an_account_anonymizes_the_row_and_drops_only_that_users_bookmarks_and_notifications()
    {
        var victimExternalId = $"oid-{Guid.NewGuid():N}";
        var otherExternalId = $"oid-{Guid.NewGuid():N}";
        var victim = await NewUserAsync("Ana", user =>
        {
            user.Email = "ana@example.com";
            user.ExternalUserId = victimExternalId;
            user.ProfileImageBlobName = OldPhoto;
        });
        var other = await NewUserAsync("Mihai", user =>
        {
            user.Email = "mihai@example.com";
            user.ExternalUserId = otherExternalId;
        });
        Remember(OldPhoto, TestFiles.Jpeg(1));

        var victimsPost = await SeedPostAsync(victim);
        var othersPost = await SeedPostAsync(other);
        await SeedCommentAsync(victimsPost, victim, "Mine");
        await SeedCommentAsync(victimsPost, other, "Yours");
        await SeedSavedAsync(victim, othersPost);
        await SeedSavedAsync(other, victimsPost);
        await SeedNotificationAsync(victim, victimsPost);
        var othersNotification = await SeedNotificationAsync(other, victimsPost);
        await SeedReportAsync(victim, othersPost);

        var createdAt = (await ReloadAsync(victim.Id)).CreatedAt;
        _time.Advance(TimeSpan.FromHours(5));

        await Service().DeleteAccountAsync(victim.Id, CancellationToken.None);

        var row = await ReloadAsync(victim.Id);
        Assert.Equal($"deleted:{victim.Id:N}", row.ExternalUserId);
        Assert.Equal("Deleted user", row.DisplayName);
        Assert.Null(row.Email);
        Assert.Null(row.ProfileImageBlobName);
        Assert.False(row.NotifyPossibleMatches);
        Assert.False(row.NotifyReportUpdates);
        Assert.False(row.NotifyActivity);
        Assert.Equal(createdAt, row.CreatedAt);
        Assert.Equal(_time.Now, row.DeletedAt);
        Assert.False(_blobs.Blobs.ContainsKey(OldPhoto));

        await using var db = database.NewContext();
        Assert.Equal(1, await db.Users.CountAsync(user => user.Id == victim.Id));
        Assert.Equal(victim.Id, await db.Posts.Where(post => post.Id == victimsPost.Id).Select(post => post.AuthorId).SingleAsync());
        Assert.Equal(2, await db.Comments.CountAsync(comment => comment.PostId == victimsPost.Id));
        Assert.Equal(0, await db.SavedPosts.CountAsync(saved => saved.UserId == victim.Id));
        Assert.Equal(1, await db.SavedPosts.CountAsync(saved => saved.UserId == other.Id && saved.PostId == victimsPost.Id));
        Assert.Equal(0, await db.Notifications.CountAsync(notification => notification.RecipientId == victim.Id));
        Assert.Equal(1, await db.Notifications.CountAsync(notification => notification.Id == othersNotification.Id));
        Assert.Equal(1, await db.PostReports.CountAsync(report => report.ReporterId == victim.Id && report.PostId == othersPost.Id));

        var bystander = await ReloadAsync(other.Id);
        Assert.Equal("Mihai", bystander.DisplayName);
        Assert.Equal("mihai@example.com", bystander.Email);
        Assert.Equal(otherExternalId, bystander.ExternalUserId);
        Assert.Null(bystander.DeletedAt);
        Assert.True(bystander.NotifyPossibleMatches);
    }

    [Fact]
    public async Task A_second_delete_is_refused_and_does_not_move_the_deletion_time()
    {
        var user = await NewUserAsync();
        await Service().DeleteAccountAsync(user.Id, CancellationToken.None);
        var deletedAt = (await ReloadAsync(user.Id)).DeletedAt;
        _time.Advance(TimeSpan.FromDays(1));

        var exception = await Assert.ThrowsAsync<ForbiddenException>(
            () => Service().DeleteAccountAsync(user.Id, CancellationToken.None));

        Assert.Equal("This account has been deleted.", exception.Message);
        Assert.Equal(deletedAt, (await ReloadAsync(user.Id)).DeletedAt);
    }

    [Fact]
    public async Task A_missing_user_cannot_be_deleted()
    {
        var exception = await Assert.ThrowsAsync<NotFoundException>(
            () => Service().DeleteAccountAsync(Guid.NewGuid(), CancellationToken.None));

        Assert.Equal("The user was not found.", exception.Message);
    }

    [Fact]
    public async Task A_storage_failure_while_deleting_the_photo_still_anonymizes_the_account()
    {
        var user = await NewUserAsync(configure: user => user.ProfileImageBlobName = OldPhoto);
        var blobs = new FakeBlobStorage();
        blobs.Blobs[OldPhoto] = TestFiles.Jpeg(1);

        await Service(blobs: new DeleteFailingStorage(blobs)).DeleteAccountAsync(user.Id, CancellationToken.None);

        var row = await ReloadAsync(user.Id);
        Assert.Equal("Deleted user", row.DisplayName);
        Assert.Null(row.ProfileImageBlobName);
        Assert.NotNull(row.DeletedAt);
        Assert.True(blobs.Blobs.ContainsKey(OldPhoto));
    }

    [Fact]
    public async Task A_failed_bookmark_delete_rolls_the_anonymization_back()
    {
        var user = await NewUserAsync(configure: user => user.Email = "ana@example.com");
        var post = await SeedPostAsync(user);
        await SeedSavedAsync(user, post);
        await SeedNotificationAsync(user, post);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service(interceptors: [new FailOnDelete()]).DeleteAccountAsync(user.Id, CancellationToken.None));

        var row = await ReloadAsync(user.Id);
        Assert.Equal("Ana Popescu", row.DisplayName);
        Assert.Equal("ana@example.com", row.Email);
        Assert.Equal(user.ExternalUserId, row.ExternalUserId);
        Assert.Null(row.DeletedAt);
        Assert.True(row.NotifyPossibleMatches);

        await using var db = database.NewContext();
        Assert.Equal(1, await db.SavedPosts.CountAsync(saved => saved.UserId == user.Id));
        Assert.Equal(1, await db.Notifications.CountAsync(notification => notification.RecipientId == user.Id));
    }

    [Fact]
    public async Task Deleting_an_account_does_not_query_posts_comments_or_reports()
    {
        var user = await NewUserAsync(configure: user => user.ProfileImageBlobName = OldPhoto);
        var post = await SeedPostAsync(user);
        await SeedCommentAsync(post, user, "Still here");
        await SeedSavedAsync(user, post);
        await SeedNotificationAsync(user, post);
        await SeedReportAsync(user, post);
        Remember(OldPhoto, TestFiles.Jpeg(1));
        var counter = new CommandCounter();

        await Service(interceptors: [counter]).DeleteAccountAsync(user.Id, CancellationToken.None);

        Assert.Contains(counter.Commands, sql =>
            sql.Contains("DELETE", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("[SavedPosts]", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(counter.Commands, sql =>
            sql.Contains("DELETE", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("[Notifications]", StringComparison.OrdinalIgnoreCase));
        AssertNoPrivateGraphs(counter);
    }

    [Fact]
    public async Task A_cancelled_call_does_not_change_the_profile()
    {
        var user = await NewUserAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Service().GetProfileAsync(user.Id, Cancelled()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Service().UpdateProfileAsync(user.Id, Rename("Maria"), null, Cancelled()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Service().DeleteAccountAsync(user.Id, Cancelled()));

        var row = await ReloadAsync(user.Id);
        Assert.Equal("Ana Popescu", row.DisplayName);
        Assert.Null(row.DeletedAt);
    }

    // =====================================================================================
    // Fixtures
    // =====================================================================================

    private async Task SeedCommentAsync(Post post, User author, string text)
    {
        await using var db = database.NewContext();
        db.Comments.Add(new Comment
        {
            PostId = post.Id,
            AuthorId = author.Id,
            Text = text,
            CreatedAt = _time.Now,
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedSavedAsync(User user, Post post)
    {
        await using var db = database.NewContext();
        db.SavedPosts.Add(new SavedPost { UserId = user.Id, PostId = post.Id, SavedAt = _time.Now });
        await db.SaveChangesAsync();
    }

    private async Task<Notification> SeedNotificationAsync(User recipient, Post post)
    {
        var notification = new Notification
        {
            RecipientId = recipient.Id,
            Type = NotificationType.Activity,
            PostId = post.Id,
            CreatedAt = _time.Now,
        };

        await using var db = database.NewContext();
        db.Notifications.Add(notification);
        await db.SaveChangesAsync();
        return notification;
    }

    private async Task SeedReportAsync(User reporter, Post post)
    {
        await using var db = database.NewContext();
        db.PostReports.Add(new PostReport
        {
            PostId = post.Id,
            ReporterId = reporter.Id,
            Reason = ReportReason.Spam,
            CreatedAt = _time.Now,
        });
        await db.SaveChangesAsync();
    }

    private static void AssertNoPrivateGraphs(CommandCounter counter)
    {
        Assert.DoesNotContain(counter.Commands, sql =>
            sql.Contains("[Posts]", StringComparison.OrdinalIgnoreCase)
            || sql.Contains("[Comments]", StringComparison.OrdinalIgnoreCase)
            || sql.Contains("[PostReports]", StringComparison.OrdinalIgnoreCase)
            || sql.Contains("[PostImages]", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class StubAccessor(HttpContext? context) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = context;
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class FailSaveChanges : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new IOException("Simulated SQL outage.");
    }

    /// <summary>Fails the bookmark/notification delete after the user update, so the transaction must roll back.</summary>
    private sealed class FailOnDelete : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("DELETE", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Simulated delete failure.");
            }

            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private sealed class DeleteFailingStorage(IBlobStorageService inner) : IBlobStorageService
    {
        public Task UploadAsync(
            BlobContainerKind container, string blobName, Stream content, string contentType,
            CancellationToken cancellationToken) =>
            inner.UploadAsync(container, blobName, content, contentType, cancellationToken);

        public Task CopyAsync(
            BlobContainerKind container, string sourceBlobName, string destinationBlobName,
            CancellationToken cancellationToken) =>
            inner.CopyAsync(container, sourceBlobName, destinationBlobName, cancellationToken);

        public Task DeleteAsync(BlobContainerKind container, string blobName, CancellationToken cancellationToken) =>
            throw new IOException("Simulated storage outage.");

        public Uri GetReadUri(BlobContainerKind container, string blobName, TimeSpan lifetime) =>
            inner.GetReadUri(container, blobName, lifetime);
    }
}
