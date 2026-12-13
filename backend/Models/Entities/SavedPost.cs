namespace Reunio.Api.Models.Entities;

/// <summary>A bookmark. Saving a post never confirms a match or changes its status.</summary>
public class SavedPost
{
    public Guid UserId { get; set; }

    public Guid PostId { get; set; }

    public DateTimeOffset SavedAt { get; set; } = DateTimeOffset.UtcNow;

    public User User { get; set; } = null!;

    public Post Post { get; set; } = null!;
}
