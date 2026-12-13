using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Reunio.Api.Configuration;
using Reunio.Api.Services.Analysis;

namespace Reunio.Api.Services.Validation;

/// <summary>
/// One photo after validation: the sanitized bytes that will be stored, and the fingerprint of those bytes.
/// </summary>
public sealed record PreparedPhoto(byte[] Bytes, string ContentType, string Sha256)
{
    public long Length => Bytes.LongLength;

    public PhotoFingerprint Fingerprint => new(ContentType, Length, Sha256);
}

/// <summary>Errors, and one prepared photo per upload that passed (only complete when Errors is empty).</summary>
public sealed record PhotoInspection(IReadOnlyList<string> Errors, IReadOnlyList<PreparedPhoto> Photos);

/// <summary>
/// Validates uploaded photos by count, size and file signature (the client's Content-Type and file name are not trusted),
/// then re-encodes each one once. The fingerprint is of the sanitized bytes, which is what analyze stores and what
/// publish compares.
/// </summary>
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
    /// A photo is decoded and re-encoded here, and the returned bytes are what callers store.
    /// </summary>
    public static async Task<PhotoInspection> InspectAsync(
        IReadOnlyList<IFormFile> photos, StorageOptions options, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var prepared = new List<PreparedPhoto>();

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
            return new PhotoInspection(errors, prepared);
        }

        for (var index = 0; index < photos.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var photo = photos[index];

            if (photo.Length == 0 || photo.Length > options.MaxPhotoSizeBytes)
            {
                errors.Add(SizeMessage(index, options));
                continue;
            }

            byte[] original;
            try
            {
                original = new byte[checked((int)photo.Length)];
                await using var stream = photo.OpenReadStream();
                await stream.ReadExactlyAsync(original, cancellationToken);
            }
            catch (EndOfStreamException)
            {
                errors.Add(InvalidMessage(index));
                continue;
            }

            var detected = DetectContentType(original);
            if (detected is null)
            {
                errors.Add(TypeMessage(index));
                continue;
            }

            var sanitized = ImageSanitizer.Sanitize(original, detected, options.MaxPhotoSizeBytes);
            if (!sanitized.Succeeded)
            {
                errors.Add(sanitized.Rejection switch
                {
                    ImageRejection.TooManyPixels => DimensionMessage(index),
                    ImageRejection.TooManyBytes => SizeMessage(index, options),
                    ImageRejection.Unsupported => $"Photo {index + 1} must be a single image.",
                    _ => InvalidMessage(index),
                });
                continue;
            }

            var bytes = sanitized.Bytes!;
            var hash = SHA256.HashData(bytes);
            prepared.Add(new PreparedPhoto(bytes, detected, Convert.ToHexStringLower(hash)));
        }

        return new PhotoInspection(errors, prepared);
    }

    private static string SizeMessage(int index, StorageOptions options) =>
        $"Photo {index + 1} must be between 1 byte and {options.MaxPhotoSizeBytes / (1024 * 1024)} MB.";

    private static string DimensionMessage(int index) =>
        $"Photo {index + 1} must be at most {ImageSanitizer.MaxEdgePixels} pixels on a side and at most {ImageSanitizer.MaxTotalPixels} pixels in total.";

    private static string TypeMessage(int index) =>
        $"Photo {index + 1} must be a JPEG, PNG or WebP image.";

    private static string InvalidMessage(int index) =>
        $"Photo {index + 1} is not a valid image.";

    private static string? DetectContentType(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return Jpeg;
        }

        if (header.Length >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47)
        {
            return Png;
        }

        // "RIFF" .... "WEBP"
        if (header.Length >= 12
            && header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
            && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50)
        {
            return WebP;
        }

        return null;
    }
}
