using System.Text;

namespace Reunio.Api.Tests;

/// <summary>
/// Inserts metadata into otherwise clean images so tests can prove the sanitizer removes it.
/// The TIFF is little-endian ("II"), which is what phone JPEGs use.
/// </summary>
internal static class TestImageMetadata
{
    public static byte[] WithOrientation(byte[] jpeg, ushort orientation) =>
        InsertExif(jpeg, OrientationTiff(orientation));

    /// <summary>EXIF GPS: 44°25'36.50" N, 26°6'9.00" E, the kind of fix a phone writes into a photo.</summary>
    public static byte[] WithGps(byte[] jpeg) => InsertExif(jpeg, GpsTiff());

    /// <summary>APP2 ICC profile segment. The marker text is not a real profile; the sanitizer must drop the segment.</summary>
    public const string IccMarker = "REUNIO-ICC-MARKER";

    /// <summary>APP1 XMP packet. The marker text is how the test finds the packet without an XMP parser.</summary>
    public const string XmpMarker = "REUNIO-XMP-MARKER";

    public static byte[] WithIccProfile(byte[] jpeg) =>
        InsertAppSegment(jpeg, marker: 0xE2, Payload("ICC_PROFILE\0", [1, 1], IccMarker));

    public static byte[] WithXmp(byte[] jpeg)
    {
        var packet = "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>"
            + "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" + XmpMarker + "</x:xmpmeta>"
            + "<?xpacket end=\"w\"?>";
        return InsertAppSegment(jpeg, marker: 0xE1, Payload("http://ns.adobe.com/xap/1.0/\0", [], packet));
    }

    public static byte[] WithPngComment(byte[] png, string keyword, string value)
    {
        var iend = png.AsSpan().IndexOf("IEND"u8);
        if (iend < 4)
        {
            throw new InvalidOperationException("The PNG has no IEND chunk.");
        }

        var chunk = PngTextChunk(keyword, value);
        var insertAt = iend - 4;
        var result = new byte[png.Length + chunk.Length];
        png.AsSpan(0, insertAt).CopyTo(result);
        chunk.CopyTo(result.AsSpan(insertAt));
        png.AsSpan(insertAt).CopyTo(result.AsSpan(insertAt + chunk.Length));
        return result;
    }

    private static byte[] InsertExif(byte[] jpeg, byte[] tiff)
    {
        if (jpeg.Length < 2 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            throw new InvalidOperationException("Not a JPEG.");
        }

        var payloadLength = 6 + tiff.Length;
        var segment = new byte[4 + payloadLength];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        var segmentLength = payloadLength + 2;
        segment[2] = (byte)(segmentLength >> 8);
        segment[3] = (byte)segmentLength;
        "Exif\0\0"u8.CopyTo(segment.AsSpan(4));
        tiff.CopyTo(segment.AsSpan(10));

        var result = new byte[jpeg.Length + segment.Length];
        result[0] = 0xFF;
        result[1] = 0xD8;
        segment.CopyTo(result.AsSpan(2));
        jpeg.AsSpan(2).CopyTo(result.AsSpan(2 + segment.Length));
        return result;
    }

    private static byte[] InsertAppSegment(byte[] jpeg, byte marker, byte[] payload)
    {
        if (jpeg.Length < 2 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            throw new InvalidOperationException("Not a JPEG.");
        }

        if (payload.Length > 65533)
        {
            throw new InvalidOperationException("APP segment is limited to 65533 bytes.");
        }

        var segmentLength = payload.Length + 2;
        var segment = new byte[2 + segmentLength];
        segment[0] = 0xFF;
        segment[1] = marker;
        segment[2] = (byte)(segmentLength >> 8);
        segment[3] = (byte)segmentLength;
        payload.CopyTo(segment.AsSpan(4));

        var result = new byte[jpeg.Length + segment.Length];
        result[0] = 0xFF;
        result[1] = 0xD8;
        segment.CopyTo(result.AsSpan(2));
        jpeg.AsSpan(2).CopyTo(result.AsSpan(2 + segment.Length));
        return result;
    }

    private static byte[] Payload(string header, byte[] prefix, string body)
    {
        var headerBytes = Encoding.ASCII.GetBytes(header);
        var bodyBytes = Encoding.ASCII.GetBytes(body);
        var payload = new byte[headerBytes.Length + prefix.Length + bodyBytes.Length];
        headerBytes.CopyTo(payload);
        prefix.CopyTo(payload.AsSpan(headerBytes.Length));
        bodyBytes.CopyTo(payload.AsSpan(headerBytes.Length + prefix.Length));
        return payload;
    }

    private static byte[] OrientationTiff(ushort orientation)
    {
        var bytes = new List<byte>();
        U16(bytes, 0x4949);
        U16(bytes, 42);
        U32(bytes, 8);
        U16(bytes, 1);
        Entry(bytes, 0x0112, type: 3, count: 1, value: orientation);
        U32(bytes, 0);
        return bytes.ToArray();
    }

    private static byte[] GpsTiff()
    {
        // IFD0 is one GPS-pointer entry. The GPS IFD holds the four coordinate tags.
        const int gpsIfd = 8 + 2 + 12 + 4;
        const int latitudeAt = gpsIfd + 2 + (4 * 12) + 4;
        const int longitudeAt = latitudeAt + 24;

        var bytes = new List<byte>();
        U16(bytes, 0x4949);
        U16(bytes, 42);
        U32(bytes, 8);
        U16(bytes, 1);
        Entry(bytes, 0x8825, type: 4, count: 1, value: gpsIfd);
        U32(bytes, 0);

        U16(bytes, 4);
        Entry(bytes, 0x0001, type: 2, count: 2, value: (byte)'N');
        Entry(bytes, 0x0002, type: 5, count: 3, value: latitudeAt);
        Entry(bytes, 0x0003, type: 2, count: 2, value: (byte)'E');
        Entry(bytes, 0x0004, type: 5, count: 3, value: longitudeAt);
        U32(bytes, 0);
        Rational(bytes, 44, 1);
        Rational(bytes, 25, 1);
        Rational(bytes, 3650, 100);
        Rational(bytes, 26, 1);
        Rational(bytes, 6, 1);
        Rational(bytes, 900, 100);
        return bytes.ToArray();
    }

    private static byte[] PngTextChunk(string keyword, string value)
    {
        var data = Encoding.Latin1.GetBytes(keyword + "\0" + value);
        var crcInput = new byte[4 + data.Length];
        "tEXt"u8.CopyTo(crcInput);
        data.CopyTo(crcInput.AsSpan(4));
        var crc = Crc32(crcInput);

        var chunk = new byte[8 + data.Length + 4];
        WriteBe32(chunk, 0, (uint)data.Length);
        crcInput.CopyTo(chunk.AsSpan(4));
        WriteBe32(chunk, 4 + crcInput.Length, crc);
        return chunk;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    private static void Entry(List<byte> bytes, ushort tag, ushort type, uint count, uint value)
    {
        U16(bytes, tag);
        U16(bytes, type);
        U32(bytes, count);
        U32(bytes, value);
    }

    private static void Rational(List<byte> bytes, uint numerator, uint denominator)
    {
        U32(bytes, numerator);
        U32(bytes, denominator);
    }

    private static void U16(List<byte> bytes, ushort value)
    {
        bytes.Add((byte)value);
        bytes.Add((byte)(value >> 8));
    }

    private static void U32(List<byte> bytes, uint value)
    {
        bytes.Add((byte)value);
        bytes.Add((byte)(value >> 8));
        bytes.Add((byte)(value >> 16));
        bytes.Add((byte)(value >> 24));
    }

    private static void WriteBe32(byte[] target, int offset, uint value)
    {
        target[offset] = (byte)(value >> 24);
        target[offset + 1] = (byte)(value >> 16);
        target[offset + 2] = (byte)(value >> 8);
        target[offset + 3] = (byte)value;
    }
}
