using Microsoft.AspNetCore.Http;
using Reunio.Api.Configuration;
using Reunio.Api.Services.Validation;
using SkiaSharp;

namespace Reunio.Api.Tests;

/// <summary>
/// Photo bytes are re-encoded once before anything is stored. These tests do not touch the database:
/// the analyze/publish agreement is covered with the development pipeline, and profile photos with UserServiceTests.
/// </summary>
public class ImageSanitizationTests
{
    private static readonly byte[] ExifHeader = "Exif\0\0"u8.ToArray();
    private static readonly byte[] GpsPointer = [0x25, 0x88];

    [Fact]
    public async Task A_jpeg_with_gps_exif_is_stored_without_that_metadata()
    {
        var original = TestImageMetadata.WithGps(TestFiles.Jpeg(7));
        AssertHas(original, ExifHeader);
        AssertHas(original, GpsPointer);

        var inspection = await InspectAsync(original);

        var stored = Assert.Single(inspection.Photos);
        Assert.Equal(PhotoRules.Jpeg, stored.ContentType);
        AssertLacks(stored.Bytes, ExifHeader);
        AssertLacks(stored.Bytes, GpsPointer);
        Assert.NotEqual(original, stored.Bytes);
        using var decoded = SKBitmap.Decode(stored.Bytes);
        Assert.NotNull(decoded);
        Assert.True(decoded.Width > 0 && decoded.Height > 0);
    }

    [Fact]
    public async Task Orientation_is_applied_and_the_exif_tag_is_not_kept()
    {
        using var bitmap = new SKBitmap(40, 20);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = SKColors.Red, Style = SKPaintStyle.Fill })
        {
            canvas.Clear(SKColors.Blue);
            canvas.DrawRect(new SKRect(0, 0, 20, 20), paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, ImageSanitizer.LossyQuality);
        var original = TestImageMetadata.WithOrientation(encoded!.ToArray(), orientation: 6);

        var stored = Assert.Single((await InspectAsync(original)).Photos).Bytes;

        AssertLacks(stored, ExifHeader);
        using var codec = SKCodec.Create(SKData.CreateCopy(stored));
        Assert.NotNull(codec);
        Assert.True(codec.EncodedOrigin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default);
        using var decoded = SKBitmap.Decode(stored);
        Assert.Equal(20, decoded!.Width);
        Assert.Equal(40, decoded.Height);

        // 90 degrees clockwise moves the red left half to the top.
        var top = decoded.GetPixel(10, 8);
        var bottom = decoded.GetPixel(10, 32);
        Assert.True(top.Red > 200 && top.Blue < 80, $"top pixel was {top}");
        Assert.True(bottom.Blue > 200 && bottom.Red < 80, $"bottom pixel was {bottom}");
    }

    [Theory]
    [InlineData("png")]
    [InlineData("webp")]
    public async Task Png_and_webp_are_accepted_and_come_back_as_that_format(string kind)
    {
        var original = kind == "png"
            ? TestImageMetadata.WithPngComment(TestFiles.Png(2), "Comment", "GPS 44.4268,26.1025")
            : TestFiles.WebP(3);

        var stored = Assert.Single((await InspectAsync(original)).Photos);

        Assert.Equal(kind == "png" ? PhotoRules.Png : PhotoRules.WebP, stored.ContentType);
        using var decoded = SKBitmap.Decode(stored.Bytes);
        Assert.NotNull(decoded);
        Assert.Equal(24, decoded.Width);
        Assert.Equal(16, decoded.Height);
        if (kind == "png")
        {
            AssertLacks(stored.Bytes, "GPS 44.4268,26.1025"u8.ToArray());
        }
    }

    [Fact]
    public async Task A_transparent_png_pixel_stays_transparent()
    {
        using var bitmap = new SKBitmap(8, 8);
        bitmap.Erase(SKColors.Blue);
        bitmap.SetPixel(1, 1, new SKColor(255, 0, 0, 0));
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);

        var stored = Assert.Single((await InspectAsync(encoded!.ToArray())).Photos).Bytes;

        using var decoded = SKBitmap.Decode(stored);
        Assert.Equal(0, decoded!.GetPixel(1, 1).Alpha);
        Assert.Equal(255, decoded.GetPixel(0, 0).Alpha);
        Assert.True(decoded.GetPixel(0, 0).Blue > 200);
    }

    [Fact]
    public async Task Sanitizing_the_same_bytes_twice_produces_the_same_fingerprint()
    {
        var original = TestImageMetadata.WithGps(TestFiles.Jpeg(4));
        var first = await InspectAsync(original);
        var second = await InspectAsync(original);

        Assert.Equal(first.Photos[0].Bytes, second.Photos[0].Bytes);
        Assert.Equal(first.Photos[0].Sha256, second.Photos[0].Sha256);
        Assert.Equal(first.Photos[0].Length, first.Photos[0].Bytes.LongLength);
        Assert.NotEqual(await InspectAsync(TestFiles.Jpeg(1)), await InspectAsync(TestFiles.Jpeg(2)), comparer: PhotoInspectionComparer.Instance);
    }

    [Fact]
    public async Task The_client_file_name_and_content_type_are_ignored_and_the_upload_is_read_once()
    {
        var upload = new OneShotFormFile(TestFiles.Jpeg(5), fileName: "../../windows/evil.exe", contentType: "text/plain");

        var inspection = await PhotoRules.InspectAsync([upload], new StorageOptions(), CancellationToken.None);

        var photo = Assert.Single(inspection.Photos);
        Assert.Empty(inspection.Errors);
        Assert.Equal(PhotoRules.Jpeg, photo.ContentType);
        Assert.Equal(await TestFiles.SanitizedAsync(TestFiles.Jpeg(5)), photo.Bytes);
    }

    [Fact]
    public async Task Empty_corrupt_unsupported_and_oversized_files_are_rejected()
    {
        var options = new StorageOptions();
        var empty = new FormFile(new MemoryStream(), 0, 0, "photos", "empty.jpg");
        var text = TestFiles.File("hello"u8.ToArray());
        var gif = TestFiles.File("GIF89a"u8.ToArray());
        var corrupt = TestFiles.File([0xFF, 0xD8, 0xFF, 0x00, 0x01, 0x02, 0x03, 0x04]);
        var huge = new FormFile(new MemoryStream(TestFiles.Jpeg(1)), 0, options.MaxPhotoSizeBytes + 1, "photos", "big.jpg");

        Assert.Contains("between 1 byte and 8 MB", (await PhotoRules.InspectAsync([empty], options, CancellationToken.None)).Errors[0]);
        Assert.Contains("JPEG, PNG or WebP", (await PhotoRules.InspectAsync([text], options, CancellationToken.None)).Errors[0]);
        Assert.Contains("JPEG, PNG or WebP", (await PhotoRules.InspectAsync([gif], options, CancellationToken.None)).Errors[0]);
        Assert.Contains("not a valid image", (await PhotoRules.InspectAsync([corrupt], options, CancellationToken.None)).Errors[0]);
        Assert.Contains("between 1 byte and 8 MB", (await PhotoRules.InspectAsync([huge], options, CancellationToken.None)).Errors[0]);
    }

    [Fact]
    public void A_jpeg_loses_its_icc_profile_and_xmp_packet()
    {
        var icc = TestImageMetadata.WithIccProfile(TestFiles.Jpeg(9));
        var xmp = TestImageMetadata.WithXmp(TestFiles.Jpeg(9));
        AssertHas(icc, System.Text.Encoding.ASCII.GetBytes(TestImageMetadata.IccMarker));
        AssertHas(icc, "ICC_PROFILE\0"u8.ToArray());
        AssertHas(xmp, System.Text.Encoding.ASCII.GetBytes(TestImageMetadata.XmpMarker));
        AssertHas(xmp, "http://ns.adobe.com/xap/1.0/\0"u8.ToArray());

        var strippedIcc = ImageSanitizer.Sanitize(icc, PhotoRules.Jpeg, long.MaxValue);
        var strippedXmp = ImageSanitizer.Sanitize(xmp, PhotoRules.Jpeg, long.MaxValue);

        Assert.True(strippedIcc.Succeeded);
        Assert.True(strippedXmp.Succeeded);
        // The uploaded profile and packet are gone. A re-encode may attach a fresh encoder profile; that is not the original.
        AssertLacks(strippedIcc.Bytes!, System.Text.Encoding.ASCII.GetBytes(TestImageMetadata.IccMarker));
        AssertLacks(strippedXmp.Bytes!, System.Text.Encoding.ASCII.GetBytes(TestImageMetadata.XmpMarker));
        AssertLacks(strippedXmp.Bytes!, "http://ns.adobe.com/xap/1.0/"u8.ToArray());
        AssertLacks(strippedXmp.Bytes!, "xpacket"u8.ToArray());

        using var decoded = SKBitmap.Decode(strippedIcc.Bytes);
        Assert.Equal(24, decoded!.Width);
        Assert.Equal(16, decoded.Height);
    }

    [Fact]
    public void An_image_within_the_edge_limit_but_over_the_pixel_budget_is_rejected_before_decoding()
    {
        const int width = ImageSanitizer.MaxEdgePixels;
        const int height = 6250;
        Assert.True(width <= ImageSanitizer.MaxEdgePixels);
        Assert.True(height <= ImageSanitizer.MaxEdgePixels);
        Assert.True((long)width * height > ImageSanitizer.MaxTotalPixels);

        // A real JPEG whose SOF0 size is rewritten. The scan still belongs to the original small photo, so decoding
        // it fails. Reading the header and refusing first reports the pixel budget instead.
        var source = TestFiles.Jpeg(11);
        int originalWidth;
        int originalHeight;
        using (var data = SKData.CreateCopy(source))
        using (var header = SKCodec.Create(data))
        {
            Assert.NotNull(header);
            originalWidth = header.Info.Width;
            originalHeight = header.Info.Height;
        }

        var unchanged = JpegDeclaring(source, originalWidth, originalHeight);
        var overBudget = JpegDeclaring(source, width, height);

        Assert.True(ImageSanitizer.Sanitize(unchanged, PhotoRules.Jpeg, long.MaxValue).Succeeded);
        Assert.Equal(ImageRejection.TooManyPixels, ImageSanitizer.Sanitize(overBudget, PhotoRules.Jpeg, long.MaxValue).Rejection);
    }

    [Fact]
    public async Task An_image_larger_than_the_pixel_cap_is_rejected_before_it_is_stored()
    {
        using var bitmap = new SKBitmap(ImageSanitizer.MaxEdgePixels + 1, 1);
        bitmap.Erase(SKColors.Green);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);

        var inspection = await InspectAsync(encoded!.ToArray());

        Assert.Contains($"{ImageSanitizer.MaxEdgePixels} pixels", Assert.Single(inspection.Errors));
        Assert.Empty(inspection.Photos);
    }

    [Fact]
    public async Task A_file_whose_re_encode_exceeds_the_size_limit_is_rejected()
    {
        using var bitmap = new SKBitmap(64, 64);
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                bitmap.SetPixel(x, y, new SKColor((byte)(x * 3 + y), (byte)(y * 5), (byte)(x + y * 2)));
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var tiny = image.Encode(SKEncodedImageFormat.Jpeg, 5);
        var original = tiny!.ToArray();
        var expanded = ImageSanitizer.Sanitize(original, PhotoRules.Jpeg, long.MaxValue);
        Assert.True(expanded.Succeeded);
        Assert.True(expanded.Bytes!.Length > original.Length);

        var inspection = await PhotoRules.InspectAsync(
            [TestFiles.File(original)],
            new StorageOptions { MaxPhotoSizeBytes = original.Length },
            CancellationToken.None);

        Assert.Contains("between 1 byte", Assert.Single(inspection.Errors));
        Assert.Empty(inspection.Photos);
    }

    /// <summary>Rewrites the SOF0 height and width. The entropy scan is left as it was.</summary>
    private static byte[] JpegDeclaring(byte[] jpeg, int width, int height)
    {
        var copy = (byte[])jpeg.Clone();
        for (var i = 0; i < copy.Length - 9; i++)
        {
            if (copy[i] == 0xFF && copy[i + 1] == 0xC0)
            {
                copy[i + 5] = (byte)(height >> 8);
                copy[i + 6] = (byte)height;
                copy[i + 7] = (byte)(width >> 8);
                copy[i + 8] = (byte)width;
                return copy;
            }
        }

        throw new InvalidOperationException("The JPEG has no SOF0 marker.");
    }

    private static Task<PhotoInspection> InspectAsync(byte[] bytes) =>
        PhotoRules.InspectAsync([TestFiles.File(bytes)], new StorageOptions(), CancellationToken.None);

    private static void AssertHas(byte[] haystack, byte[] needle) =>
        Assert.True(haystack.AsSpan().IndexOf(needle) >= 0);

    private static void AssertLacks(byte[] haystack, byte[] needle) =>
        Assert.True(haystack.AsSpan().IndexOf(needle) < 0);

    /// <summary>Compares the sanitized bytes, so two inspections of different photos are not equal.</summary>
    private sealed class PhotoInspectionComparer : IEqualityComparer<PhotoInspection>
    {
        public static readonly PhotoInspectionComparer Instance = new();

        public bool Equals(PhotoInspection? x, PhotoInspection? y) =>
            x!.Photos[0].Bytes.AsSpan().SequenceEqual(y!.Photos[0].Bytes);

        public int GetHashCode(PhotoInspection obj) => obj.Photos[0].Sha256.GetHashCode(StringComparison.Ordinal);
    }
}
