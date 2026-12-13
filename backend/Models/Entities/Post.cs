using Reunio.Api.Models.Enums;

namespace Reunio.Api.Models.Entities;

/// <summary>A published report of a lost or found animal. One entity for both types.</summary>
public class Post
{
    /// <summary>For published posts this equals the analysis id of the publish ticket (publish idempotency).</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid AuthorId { get; set; }

    public PostType Type { get; set; }

    /// <summary>Required. Unknown is only valid for Found posts.</summary>
    public AnimalSpecies Species { get; set; }

    /// <summary>Lost posts only. A Found post must not have a name.</summary>
    public string? AnimalName { get; set; }

    public string? Breed { get; set; }

    /// <summary>Colour, markings, collar, microchip, behaviour...</summary>
    public string? IdentifyingDetails { get; set; }

    public string? Description { get; set; }

    /// <summary>Last known location (Lost) or where the animal was found (Found). Never the author's current location.</summary>
    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public string? LocationDescription { get; set; }

    /// <summary>
    /// Stored as the author submitted it. The coordinates above are always the exact point they placed;
    /// this flag does not move the pin.
    /// </summary>
    public bool IsLocationApproximate { get; set; }

    /// <summary>When the animal was lost or found (a moment in time, stored in UTC).</summary>
    public DateTimeOffset IncidentAt { get; set; }

    public PostStatus Status { get; set; } = PostStatus.Active;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? ResolvedAt { get; set; }

    public User Author { get; set; } = null!;

    public ICollection<PostImage> Images { get; set; } = new List<PostImage>();

    public ICollection<Comment> Comments { get; set; } = new List<Comment>();

    public ICollection<SavedPost> SavedByUsers { get; set; } = new List<SavedPost>();

    public ICollection<PostReport> Reports { get; set; } = new List<PostReport>();
}
