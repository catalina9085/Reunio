using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.Data;
using Reunio.Api.DTOs.Users;
using Reunio.Api.Integrations.Storage;
using Reunio.Api.Models;
using Reunio.Api.Models.Entities;
using Reunio.Api.Services.Interfaces;
using Reunio.Api.Services.Mapping;
using Reunio.Api.Services.Validation;

namespace Reunio.Api.Services;

/// <summary>
/// The signed-in user's own profile. The controller passes the id from <see cref="ICurrentUserService"/>;
/// this service never reads a client-supplied identity, and every operation is limited to that one row.
///
/// Rules this service enforces (the controller only forwards):
///  - The profile is the owner's view: display name, email, photo read URL and notification preferences.
///    The external id, the blob name and deletion metadata are never returned.
///  - A profile update writes the display name and, optionally, the profile photo. Email, the external id,
///    the id, the creation time and the notification preferences are left as they are.
///  - Notification preferences are replaced from their own request and change nothing else on the row.
///  - A missing user is 404. An anonymized account is 403 with the same message sign-in uses, and none of
///    its remaining columns are changed.
///  - Account deletion calls <see cref="User.Anonymize"/>, then deletes that user's saved posts and
///    notifications, in one transaction. The user row is never removed. Posts, comments and moderation
///    reports stay, still attributed to the anonymized author. Other people's bookmarks and notifications
///    are not touched. The profile blob is deleted afterwards, best effort: a storage failure does not
///    undo the anonymization and does not fail the request.
///  - Photos are checked with <see cref="PhotoRules"/> (signature, not the client's content type), sanitized
///    once, and stored under a generated name. The previous blob is deleted only after the new name is committed.
/// </summary>
public sealed class UserService(
    ReunioDbContext db,
    PostMapper mapper,
    IBlobStorageService blobs,
    IOptions<StorageOptions> storageOptions,
    TimeProvider time,
    ILogger<UserService> logger) : IUserService
{
    private const string MissingMessage = "The user was not found.";

    // Same wording as CurrentUserService: a deleted account is refused, not presented as a profile.
    private const string DeletedMessage = "This account has been deleted.";

    private static readonly string DisplayNameLengthMessage =
        $"The display name must be between {ValidationLimits.DisplayNameMin} and {ValidationLimits.DisplayName} characters.";

    private const string DisplayNameCharactersMessage = "The display name contains characters that are not allowed.";

    private const string PhotoConflictMessage =
        "A profile photo upload cannot include removal of the current photo.";

    public async Task<UserProfileDto> GetProfileAsync(Guid userId, CancellationToken cancellationToken)
    {
        var row = await LoadProfileAsync(userId, cancellationToken);
        return ToProfile(row);
    }

    public async Task<UserProfileDto> UpdateProfileAsync(
        Guid userId, UpdateProfileRequestDto request, IFormFile? profileImage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var displayName = NormalizeDisplayName(request.DisplayName);
        if (profileImage is not null && request.RemoveProfileImage)
        {
            throw new BadRequestException(PhotoConflictMessage);
        }

        PreparedPhoto? prepared = null;
        if (profileImage is not null)
        {
            prepared = await ValidatePhotoAsync(profileImage, cancellationToken);
        }

        var user = await LoadTrackedAsync(userId, cancellationToken);
        var previousBlob = user.ProfileImageBlobName;
        string? uploadedBlob = null;

        try
        {
            if (prepared is not null)
            {
                uploadedBlob = NewBlobName(user.Id, prepared.ContentType);
                await UploadPhotoAsync(uploadedBlob, prepared, cancellationToken);
                user.ProfileImageBlobName = uploadedBlob;
            }
            else if (request.RemoveProfileImage)
            {
                user.ProfileImageBlobName = null;
            }

            user.DisplayName = displayName;
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && uploadedBlob is not null)
        {
            // The new blob is unreferenced unless the row was committed. SaveChanges rolls back its own
            // transaction on failure, so the previous name is still the one in the database.
            await DeletePhotoBestEffortAsync(uploadedBlob, user.Id, CancellationToken.None);
            throw;
        }

        if (!string.IsNullOrEmpty(previousBlob) && previousBlob != user.ProfileImageBlobName)
        {
            await DeletePhotoBestEffortAsync(previousBlob, user.Id, cancellationToken);
        }

        return ToProfile(user);
    }

    public async Task<NotificationPreferencesDto> UpdateNotificationPreferencesAsync(
        Guid userId, NotificationPreferencesDto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await LoadTrackedAsync(userId, cancellationToken);
        user.NotifyPossibleMatches = request.PossibleMatches;
        user.NotifyReportUpdates = request.ReportUpdates;
        user.NotifyActivity = request.Activity;
        await db.SaveChangesAsync(cancellationToken);

        return ToPreferences(user);
    }

    public async Task DeleteAccountAsync(Guid userId, CancellationToken cancellationToken)
    {
        var blobName = await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            // A retried attempt must not keep the anonymized entity from the failed one.
            db.ChangeTracker.Clear();

            var user = await LoadTrackedAsync(userId, ct);
            var photo = user.ProfileImageBlobName;

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            user.Anonymize(time.GetUtcNow());
            await db.SaveChangesAsync(ct);
            await db.SavedPosts.Where(saved => saved.UserId == userId).ExecuteDeleteAsync(ct);
            await db.Notifications.Where(notification => notification.RecipientId == userId).ExecuteDeleteAsync(ct);
            await transaction.CommitAsync(ct);

            return photo;
        }, cancellationToken);

        await DeletePhotoBestEffortAsync(blobName, userId, cancellationToken);
        logger.LogInformation("Anonymized the account of user {UserId}.", userId);
    }

    // ---------- Loading ----------

    /// <summary>One read-only query. Collections (posts, comments, bookmarks) are not loaded.</summary>
    private async Task<ProfileRow> LoadProfileAsync(Guid userId, CancellationToken cancellationToken)
    {
        var row = await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new ProfileRow
            {
                Id = user.Id,
                DisplayName = user.DisplayName,
                Email = user.Email,
                ProfileImageBlobName = user.ProfileImageBlobName,
                NotifyPossibleMatches = user.NotifyPossibleMatches,
                NotifyReportUpdates = user.NotifyReportUpdates,
                NotifyActivity = user.NotifyActivity,
                DeletedAt = user.DeletedAt,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            throw new NotFoundException(MissingMessage);
        }

        if (row.DeletedAt is not null)
        {
            throw new ForbiddenException(DeletedMessage);
        }

        return row;
    }

    /// <summary>The single user row, tracked so a later save writes only that row.</summary>
    private async Task<User> LoadTrackedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);
        if (user is null)
        {
            throw new NotFoundException(MissingMessage);
        }

        if (user.IsDeleted)
        {
            throw new ForbiddenException(DeletedMessage);
        }

        return user;
    }

    // ---------- Profile photo ----------

    private async Task<PreparedPhoto> ValidatePhotoAsync(IFormFile profileImage, CancellationToken cancellationToken)
    {
        var inspection = await PhotoRules.InspectAsync([profileImage], storageOptions.Value, cancellationToken);
        if (inspection.Errors.Count > 0)
        {
            throw new BadRequestException(
                string.Join(' ', inspection.Errors).Replace("Photo 1", "The profile photo", StringComparison.Ordinal));
        }

        return inspection.Photos[0];
    }

    private async Task UploadPhotoAsync(
        string blobName, PreparedPhoto photo, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new MemoryStream(photo.Bytes, writable: false);
            await blobs.UploadAsync(
                BlobContainerKind.ProfileImages, blobName, stream, photo.ContentType, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new DependencyFailureException("The profile photo could not be saved. Please try again.", exception);
        }
    }

    /// <summary>Generated name: the client's file name is never used, so it cannot escape the container.</summary>
    private static string NewBlobName(Guid userId, string contentType)
    {
        var extension = PhotoRules.ExtensionFor(contentType)
            ?? throw new InvalidOperationException("The photo type has no extension.");

        return $"profiles/{userId:N}/{Guid.NewGuid():N}{extension}";
    }

    private async Task DeletePhotoBestEffortAsync(string? blobName, Guid userId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(blobName))
        {
            return;
        }

        try
        {
            await blobs.DeleteAsync(BlobContainerKind.ProfileImages, blobName, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "The profile photo of user {UserId} could not be deleted.", userId);
        }
    }

    // ---------- Display name ----------

    /// <summary>
    /// Trims the submitted name and enforces <see cref="ValidationLimits"/>. Control characters and
    /// unpaired surrogates are rejected. The external id and the email are not accepted here at all.
    /// </summary>
    private static string NormalizeDisplayName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new BadRequestException(DisplayNameLengthMessage);
        }

        var trimmed = value.Trim();
        if (trimmed.Any(char.IsControl) || !IsWellFormedUnicode(trimmed))
        {
            throw new BadRequestException(DisplayNameCharactersMessage);
        }

        if (trimmed.Length < ValidationLimits.DisplayNameMin || trimmed.Length > ValidationLimits.DisplayName)
        {
            throw new BadRequestException(DisplayNameLengthMessage);
        }

        return trimmed;
    }

    private static bool IsWellFormedUnicode(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]))
            {
                if (index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1]))
                {
                    return false;
                }

                index++;
                continue;
            }

            if (char.IsLowSurrogate(text[index]))
            {
                return false;
            }
        }

        return true;
    }

    // ---------- Mapping ----------

    private UserProfileDto ToProfile(ProfileRow row) =>
        ToProfile(
            row.Id,
            row.DisplayName,
            row.Email,
            row.ProfileImageBlobName,
            row.NotifyPossibleMatches,
            row.NotifyReportUpdates,
            row.NotifyActivity);

    private UserProfileDto ToProfile(User user) =>
        ToProfile(
            user.Id,
            user.DisplayName,
            user.Email,
            user.ProfileImageBlobName,
            user.NotifyPossibleMatches,
            user.NotifyReportUpdates,
            user.NotifyActivity);

    private UserProfileDto ToProfile(
        Guid id,
        string displayName,
        string? email,
        string? profileImageBlobName,
        bool possibleMatches,
        bool reportUpdates,
        bool activity) => new()
        {
            Id = id,
            DisplayName = displayName,
            Email = email,
            ProfileImageUrl = mapper.ReadUrl(BlobContainerKind.ProfileImages, profileImageBlobName),
            NotificationPreferences = new NotificationPreferencesDto
            {
                PossibleMatches = possibleMatches,
                ReportUpdates = reportUpdates,
                Activity = activity,
            },
        };

    private static NotificationPreferencesDto ToPreferences(User user) => new()
    {
        PossibleMatches = user.NotifyPossibleMatches,
        ReportUpdates = user.NotifyReportUpdates,
        Activity = user.NotifyActivity,
    };

    private sealed class ProfileRow
    {
        public Guid Id { get; init; }

        public string DisplayName { get; init; } = string.Empty;

        public string? Email { get; init; }

        public string? ProfileImageBlobName { get; init; }

        public bool NotifyPossibleMatches { get; init; }

        public bool NotifyReportUpdates { get; init; }

        public bool NotifyActivity { get; init; }

        public DateTimeOffset? DeletedAt { get; init; }
    }
}
