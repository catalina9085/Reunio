using System.ComponentModel.DataAnnotations;

namespace Reunio.Api.DTOs.Common;

/// <summary>Keyset paging for infinite scrolling. The cursor is opaque: pass back the NextCursor of the previous page.</summary>
public class CursorQueryDto
{
    [StringLength(128)]
    public string? Cursor { get; set; }

    [Range(1, 50)]
    public int Limit { get; set; } = 20;
}
