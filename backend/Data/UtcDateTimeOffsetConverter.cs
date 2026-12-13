using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Reunio.Api.Data;

/// <summary>
/// Normalizes every DateTimeOffset to UTC (offset zero) when written and when read,
/// so the API always serializes the same unambiguous instant.
/// </summary>
public class UtcDateTimeOffsetConverter : ValueConverter<DateTimeOffset, DateTimeOffset>
{
    public UtcDateTimeOffsetConverter()
        : base(value => value.ToUniversalTime(), value => value.ToUniversalTime())
    {
    }
}
