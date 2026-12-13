using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace Reunio.Api.Common;

/// <summary>
/// Opaque keyset cursor: a timestamp plus a tie-breaking id. The client treats it as a string;
/// the server decodes it strictly and answers 400 for anything it didn't produce.
/// For newest-first lists the next page is "(time, id) strictly before the cursor";
/// for chronological lists (comments) it is "strictly after".
/// </summary>
public readonly record struct PageCursor(DateTimeOffset Timestamp, Guid Id)
{
    private const int MaxLength = 128;

    public string Encode()
    {
        var raw = $"{Timestamp.UtcTicks.ToString(CultureInfo.InvariantCulture)}.{Id:N}";
        return Base64Url.EncodeToString(Encoding.ASCII.GetBytes(raw));
    }

    /// <summary>Returns null for a missing cursor (first page); throws BadRequestException for an invalid one.</summary>
    public static PageCursor? Decode(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return null;
        }

        if (cursor.Length > MaxLength || !Base64Url.IsValid(cursor))
        {
            throw Invalid();
        }

        string raw;
        try
        {
            raw = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(cursor));
        }
        catch (FormatException)
        {
            throw Invalid();
        }

        var parts = raw.Split('.');
        if (parts.Length != 2
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks < DateTimeOffset.MinValue.UtcTicks
            || ticks > DateTimeOffset.MaxValue.UtcTicks
            || !Guid.TryParseExact(parts[1], "N", out var id))
        {
            throw Invalid();
        }

        return new PageCursor(new DateTimeOffset(ticks, TimeSpan.Zero), id);
    }

    private static BadRequestException Invalid() => new("The cursor is invalid.");
}
