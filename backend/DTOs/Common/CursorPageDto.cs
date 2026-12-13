namespace Reunio.Api.DTOs.Common;

public class CursorPageDto<T>
{
    public List<T> Items { get; set; } = new();

    /// <summary>Null when there are no more items.</summary>
    public string? NextCursor { get; set; }
}
