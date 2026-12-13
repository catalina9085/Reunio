using Reunio.Api.DTOs.Users;

namespace Reunio.Api.DTOs.Comments;

public class CommentDto
{
    public Guid Id { get; set; }

    public Guid PostId { get; set; }

    public UserSummaryDto Author { get; set; } = null!;

    public string Text { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }
}
