using SkiaSharp;

namespace Reunio.Api.Services.Validation;

/// <summary>Why <see cref="ImageSanitizer"/> refused a file whose signature was already a supported type.</summary>
public enum ImageRejection
{
    None,
    Corrupt,
    Unsupported,
    TooManyPixels,
    TooManyBytes,
}

/// <summary>The bytes to store, or the reason they were refused.</summary>
public readonly record struct SanitizeOutcome(byte[]? Bytes, ImageRejection Rejection)
{
    public bool Succeeded => Rejection == ImageRejection.None && Bytes is { Length: > 0 };

    public static SanitizeOutcome Ok(byte[] bytes) => new(bytes, ImageRejection.None);

    public static SanitizeOutcome Fail(ImageRejection rejection) => new(null, rejection);
}

/// <summary>
/// Re-encodes a JPEG, PNG or WebP so the stored file has no EXIF, GPS, ICC, XMP or text chunks.
/// EXIF orientation is applied to the pixels first, then the tag is dropped with the rest of the metadata.
/// The same input and settings always produce the same bytes, so analyze and publish fingerprint the same photo.
/// </summary>
public static class ImageSanitizer
{
    /// <summary>Longest side accepted before the pixels are decoded. Phone photos fit; a decompression bomb does not.</summary>
    public const int MaxEdgePixels = 8192;

    /// <summary>
    /// Most pixels accepted before the bitmap is decoded. 50 million covers a normal high-resolution phone photo
    /// (12 MP, 48 MP at 8064×6048, and 50 MP at 8160×6120) while refusing a near-square image that is legal on each
    /// side: 8192×8192 is about 67 million pixels, and the decoded RGBA bitmap alone would be roughly 256 MB.
    /// </summary>
    public const int MaxTotalPixels = 50_000_000;

    /// <summary>JPEG and WebP quality. High enough that a re-encode stays close to the original, and fixed so the bytes do not vary.</summary>
    public const int LossyQuality = 90;

    public static SanitizeOutcome Sanitize(ReadOnlySpan<byte> input, string contentType, long maxBytes)
    {
        if (input.IsEmpty || maxBytes <= 0)
        {
            return SanitizeOutcome.Fail(ImageRejection.Corrupt);
        }

        var format = FormatFor(contentType);
        if (format is null)
        {
            return SanitizeOutcome.Fail(ImageRejection.Unsupported);
        }

        // Copy once. Skia borrows the buffer for the life of the codec, and the caller's span may not outlive it.
        var owned = input.ToArray();

        try
        {
            using var data = SKData.CreateCopy(owned);
            using var codec = SKCodec.Create(data);
            if (codec is null || codec.EncodedFormat != format.Value)
            {
                return SanitizeOutcome.Fail(ImageRejection.Corrupt);
            }

            // An animation would otherwise be stored as its first frame and lose the rest.
            if (codec.FrameCount > 1)
            {
                return SanitizeOutcome.Fail(ImageRejection.Unsupported);
            }

            var width = codec.Info.Width;
            var height = codec.Info.Height;
            if (width <= 0 || height <= 0)
            {
                return SanitizeOutcome.Fail(ImageRejection.Corrupt);
            }

            // Header only so far. Reject before SKBitmap.Decode allocates the pixels.
            // 64-bit product: a 32-bit width*height overflows for a large header (50_000×50_000)
            // and the wrapped value can look smaller than this limit.
            var pixelCount = (long)width * height;
            if (width > MaxEdgePixels || height > MaxEdgePixels || pixelCount > MaxTotalPixels)
            {
                return SanitizeOutcome.Fail(ImageRejection.TooManyPixels);
            }

            using var bitmap = SKBitmap.Decode(codec);
            if (bitmap is null)
            {
                return SanitizeOutcome.Fail(ImageRejection.Corrupt);
            }

            var oriented = ApplyOrigin(bitmap, codec.EncodedOrigin);
            var ownsOriented = !ReferenceEquals(oriented, bitmap);
            try
            {
                using var image = SKImage.FromBitmap(oriented);
                using var encoded = Encode(image, format.Value);
                if (encoded is null || encoded.Size <= 0)
                {
                    return SanitizeOutcome.Fail(ImageRejection.Corrupt);
                }

                if (encoded.Size > maxBytes)
                {
                    return SanitizeOutcome.Fail(ImageRejection.TooManyBytes);
                }

                return SanitizeOutcome.Ok(encoded.ToArray());
            }
            finally
            {
                if (ownsOriented)
                {
                    oriented.Dispose();
                }
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return SanitizeOutcome.Fail(ImageRejection.Corrupt);
        }
    }

    private static SKEncodedImageFormat? FormatFor(string contentType) => contentType switch
    {
        PhotoRules.Jpeg => SKEncodedImageFormat.Jpeg,
        PhotoRules.Png => SKEncodedImageFormat.Png,
        PhotoRules.WebP => SKEncodedImageFormat.Webp,
        _ => null,
    };

    private static SKData? Encode(SKImage image, SKEncodedImageFormat format) => format switch
    {
        SKEncodedImageFormat.Jpeg => image.Encode(SKEncodedImageFormat.Jpeg, LossyQuality),
        SKEncodedImageFormat.Png => image.Encode(SKEncodedImageFormat.Png, 100),
        SKEncodedImageFormat.Webp => image.Encode(SKEncodedImageFormat.Webp, LossyQuality),
        _ => null,
    };

    /// <summary>
    /// Turns the sensor-oriented pixels into the orientation the camera displayed.
    /// Returns <paramref name="source"/> unchanged when the tag is already upright; the caller must not dispose that instance twice.
    /// </summary>
    private static SKBitmap ApplyOrigin(SKBitmap source, SKEncodedOrigin origin) => origin switch
    {
        SKEncodedOrigin.TopRight => Flip(source, horizontal: true),
        SKEncodedOrigin.BottomRight => Rotate(source, 180),
        SKEncodedOrigin.BottomLeft => Flip(source, horizontal: false),
        SKEncodedOrigin.RightTop => Rotate(source, 90),
        SKEncodedOrigin.LeftBottom => Rotate(source, 270),
        SKEncodedOrigin.LeftTop => FlipAndDispose(Rotate(source, 90), horizontal: true),
        SKEncodedOrigin.RightBottom => FlipAndDispose(Rotate(source, 90), horizontal: false),
        _ => source,
    };

    private static SKBitmap FlipAndDispose(SKBitmap source, bool horizontal)
    {
        var flipped = Flip(source, horizontal);
        source.Dispose();
        return flipped;
    }

    private static SKBitmap Rotate(SKBitmap source, int degrees)
    {
        var swap = degrees % 180 != 0;
        var result = new SKBitmap(
            swap ? source.Height : source.Width,
            swap ? source.Width : source.Height,
            source.ColorType,
            source.AlphaType);
        using var canvas = new SKCanvas(result);
        if (degrees == 90)
        {
            canvas.Translate(result.Width, 0);
            canvas.RotateDegrees(90);
        }
        else if (degrees == 270)
        {
            canvas.Translate(0, result.Height);
            canvas.RotateDegrees(270);
        }
        else
        {
            canvas.Translate(result.Width, result.Height);
            canvas.RotateDegrees(180);
        }

        canvas.DrawBitmap(source, 0, 0, SKSamplingOptions.Default, paint: null);
        return result;
    }

    private static SKBitmap Flip(SKBitmap source, bool horizontal)
    {
        var result = new SKBitmap(source.Width, source.Height, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(result);
        if (horizontal)
        {
            canvas.Scale(-1, 1);
            canvas.Translate(-source.Width, 0);
        }
        else
        {
            canvas.Scale(1, -1);
            canvas.Translate(0, -source.Height);
        }

        canvas.DrawBitmap(source, 0, 0, SKSamplingOptions.Default, paint: null);
        return result;
    }
}
