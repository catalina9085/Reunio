namespace Reunio.Api.Models.Entities;

/// <summary>A simple (non-nested) comment on a post.</summary>
public class Comment
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid PostId { get; set; }

    public Guid AuthorId { get; set; }

    public string Text { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Post Post { get; set; } = null!;

    public User Author { get; set; } = null!;
}
