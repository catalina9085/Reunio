using Reunio.Api.Models.Enums;

namespace Reunio.Api.Models.Entities;

/// <summary>A user's moderation report about a post (the "Report post" action). One per user and post.</summary>
public class PostReport
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid PostId { get; set; }

    public Guid ReporterId { get; set; }

    public ReportReason Reason { get; set; }

    /// <summary>Required when <see cref="Reason"/> is Other.</summary>
    public string? Details { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Post Post { get; set; } = null!;

    public User Reporter { get; set; } = null!;
}
