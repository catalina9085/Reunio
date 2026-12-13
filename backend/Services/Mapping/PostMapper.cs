using Microsoft.Extensions.Options;
using Reunio.Api.Common;
using Reunio.Api.Configuration;
using Reunio.Api.DTOs.Notifications;
using Reunio.Api.DTOs.Posts;
using Reunio.Api.DTOs.Users;
using Reunio.Api.Integrations.Storage;
using Reunio.Api.Models.Entities;

namespace Reunio.Api.Services.Mapping;

/// <summary>
/// Entity -> DTO mapping. This is where blob names become read URLs (generated per response,
/// never stored) and where approximate locations are blurred for other users.
/// Callers must load Author and Images (and RelatedPost/Post for notifications).
/// </summary>
public sealed class PostMapper(IBlobStorageService blobs, IOptions<StorageOptions> storageOptions)
{
    private const int ShortDescriptionLength = 140;

    private TimeSpan ReadLifetime => TimeSpan.FromMinutes(storageOptions.Value.ReadUrlLifetimeMinutes);

    public string? ReadUrl(BlobContainerKind container, string? blobName) =>
        string.IsNullOrEmpty(blobName) ? null : blobs.GetReadUri(container, blobName, ReadLifetime).ToString();

    public UserSummaryDto ToUserSummary(User user) => new()
    {
        Id = user.Id,
        DisplayName = user.DisplayName,
        ProfileImageUrl = ReadUrl(BlobContainerKind.ProfileImages, user.ProfileImageBlobName),
        IsDeleted = user.IsDeleted,
    };

    public PostSummaryDto ToSummary(Post post, Guid viewerId, bool isSaved)
    {
        var dto = new PostSummaryDto();
        Fill(dto, post, viewerId, isSaved);
        return dto;
    }

    public PostDetailsDto ToDetails(Post post, Guid viewerId, bool isSaved, int commentCount)
    {
        var dto = new PostDetailsDto
        {
            IdentifyingDetails = post.IdentifyingDetails,
            Description = post.Description,
            UpdatedAt = post.UpdatedAt,
            ResolvedAt = post.ResolvedAt,
            IsOwner = post.AuthorId == viewerId,
            CommentCount = commentCount,
            Images = post.Images
                .OrderBy(image => image.SortOrder)
                .Select(image => new PostImageDto
                {
                    Id = image.Id,
                    Url = ReadUrl(BlobContainerKind.PostImages, image.BlobName)!,
                    SortOrder = image.SortOrder,
                })
                .ToList(),
        };

        Fill(dto, post, viewerId, isSaved);
        return dto;
    }

    public NotificationDto ToNotification(Notification notification, Guid viewerId, IReadOnlySet<Guid> savedPostIds) => new()
    {
        Id = notification.Id,
        Type = notification.Type,
        Post = ToSummary(notification.Post, viewerId, savedPostIds.Contains(notification.PostId)),
        RelatedPost = notification.RelatedPost is null
            ? null
            : ToSummary(notification.RelatedPost, viewerId, savedPostIds.Contains(notification.RelatedPost.Id)),
        CreatedAt = notification.CreatedAt,
        ReadAt = notification.ReadAt,
    };

    private void Fill(PostSummaryDto dto, Post post, Guid viewerId, bool isSaved)
    {
        var isOwner = post.AuthorId == viewerId;
        var (latitude, longitude) = post.IsLocationApproximate && !isOwner
            ? GeoMath.SnapToGrid(post.Latitude, post.Longitude)
            : (post.Latitude, post.Longitude);

        var mainImage = post.Images.OrderBy(image => image.SortOrder).FirstOrDefault();

        dto.Id = post.Id;
        dto.Type = post.Type;
        dto.Status = post.Status;
        dto.Species = post.Species;
        dto.AnimalName = post.AnimalName;
        dto.Breed = post.Breed;
        dto.ShortDescription = Truncate(post.Description ?? post.IdentifyingDetails);
        dto.LocationDescription = post.LocationDescription;
        dto.Latitude = latitude;
        dto.Longitude = longitude;
        dto.IsLocationApproximate = post.IsLocationApproximate;
        dto.IncidentAt = post.IncidentAt;
        dto.MainImageUrl = ReadUrl(BlobContainerKind.PostImages, mainImage?.BlobName);
        dto.Author = ToUserSummary(post.Author);
        dto.CreatedAt = post.CreatedAt;
        dto.IsSaved = isSaved;
    }

    private static string Truncate(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty
        : text.Length <= ShortDescriptionLength ? text
        : text[..ShortDescriptionLength];
}
