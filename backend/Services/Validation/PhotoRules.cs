using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Reunio.Api.Configuration;
using Reunio.Api.Services.Analysis;

namespace Reunio.Api.Services.Validation;

/// <summary>Photos holds one fingerprint per uploaded photo, in upload order (only complete when Errors is empty).</summary>
public sealed record PhotoInspection(IReadOnlyList<string> Errors, IReadOnlyList<PhotoFingerprint> Photos);

/// <summary>Validates uploaded photos by count, size and file signature (the client's Content-Type header isn't trusted).</summary>
public static class PhotoRules
{
    public const string Jpeg = "image/jpeg";
    public const string Png = "image/png";
    public const string WebP = "image/webp";

    public static string? ExtensionFor(string contentType) => contentType switch
    {
        Jpeg => ".jpg",
        Png => ".png",
        WebP => ".webp",
        _ => null,
    };

    /// <summary>
    /// At least one photo is required; each must be a JPEG, PNG or WebP within the size limit.
    /// Also fingerprints every photo (type, size, SHA-256) so a later publish can prove it carries the same photos.
    /// </summary>
    public static async Task<PhotoInspection> InspectAsync(
        IReadOnlyList<IFormFile> photos, StorageOptions options, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var fingerprints = new List<PhotoFingerprint>();

        if (photos.Count == 0)
        {
            errors.Add("At least one photo is required.");
        }

        if (photos.Count > options.MaxPhotosPerPost)
        {
            errors.Add($"At most {options.MaxPhotosPerPost} photos are allowed.");
        }

        if (errors.Count > 0)
        {
            return new PhotoInspection(errors, fingerprints);
        }

        for (var index = 0; index < photos.Count; index++)
        {
            var photo = photos[index];

            if (photo.Length == 0 || photo.Length > options.MaxPhotoSizeBytes)
            {
                errors.Add($"Photo {index + 1} must be between 1 byte and {options.MaxPhotoSizeBytes / (1024 * 1024)} MB.");
                continue;
            }

            var detected = await DetectContentTypeAsync(photo, cancellationToken);
            if (detected is null)
            {
                errors.Add($"Photo {index + 1} must be a JPEG, PNG or WebP image.");
                continue;
            }

            await using var stream = photo.OpenReadStream();
            var hash = await SHA256.HashDataAsync(stream, cancellationToken);
            fingerprints.Add(new PhotoFingerprint(detected, photo.Length, Convert.ToHexStringLower(hash)));
        }

        return new PhotoInspection(errors, fingerprints);
    }

    private static async Task<string?> DetectContentTypeAsync(IFormFile photo, CancellationToken cancellationToken)
    {
        var header = new byte[12];
        await using var stream = photo.OpenReadStream();
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);

        if (read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return Jpeg;
        }

        if (read >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47)
        {
            return Png;
        }

        // "RIFF" .... "WEBP"
        if (read >= 12
            && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
            && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50)
        {
            return WebP;
        }

        return null;
    }
}
