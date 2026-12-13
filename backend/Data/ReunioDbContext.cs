using Microsoft.EntityFrameworkCore;
using Reunio.Api.Models;
using Reunio.Api.Models.Entities;
using Reunio.Api.Models.Enums;

namespace Reunio.Api.Data;

/// <summary>
/// The persistent model. AI analysis results, candidate matches and condition reports are
/// deliberately NOT part of it: they live in a signed, time-limited ticket (see AnalysisSession).
/// </summary>
public class ReunioDbContext : DbContext
{
    public ReunioDbContext(DbContextOptions<ReunioDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();

    public DbSet<Post> Posts => Set<Post>();

    public DbSet<PostImage> PostImages => Set<PostImage>();

    public DbSet<Comment> Comments => Set<Comment>();

    public DbSet<SavedPost> SavedPosts => Set<SavedPost>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<Organization> Organizations => Set<Organization>();

    public DbSet<PostReport> PostReports => Set<PostReport>();

    public DbSet<AnalysisTicketClaim> AnalysisTicketClaims => Set<AnalysisTicketClaim>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Enums are stored as readable strings (e.g. "Lost"). CHECK constraints and the filtered
        // notification index below rely on these exact strings (nameof of the enum members).
        configurationBuilder.Properties<PostType>().HaveConversion<string>().HaveMaxLength(16);
        configurationBuilder.Properties<PostStatus>().HaveConversion<string>().HaveMaxLength(16);
        configurationBuilder.Properties<AnimalSpecies>().HaveConversion<string>().HaveMaxLength(16);
        configurationBuilder.Properties<OrganizationType>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<NotificationType>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<ReportReason>().HaveConversion<string>().HaveMaxLength(32);

        // All moments in time are stored and returned in UTC.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeOffsetConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Delete behaviours (SQL Server rejects multiple cascade paths):
        // - Anything that references a User as an author/reporter is Restrict: users are
        //   anonymized (User.Anonymize), never hard-deleted, so history is preserved.
        // - Rows that only make sense with their parent (images, comments, reports, bookmarks,
        //   notifications) cascade. Cascading deletes database rows only: blobs are NOT deleted
        //   with them, and v1 exposes no permanent post deletion (posts are Resolved instead).

        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(user => user.ExternalUserId).HasMaxLength(ValidationLimits.ExternalUserId).IsRequired();
            entity.Property(user => user.DisplayName).HasMaxLength(ValidationLimits.DisplayName).IsRequired();
            entity.Property(user => user.Email).HasMaxLength(ValidationLimits.Email);
            entity.Property(user => user.ProfileImageBlobName).HasMaxLength(ValidationLimits.BlobName);

            // Sign-in: find the user by the token's subject.
            entity.HasIndex(user => user.ExternalUserId).IsUnique();
        });

        modelBuilder.Entity<Post>(entity =>
        {
            entity.Property(post => post.AnimalName).HasMaxLength(ValidationLimits.AnimalName);
            entity.Property(post => post.Breed).HasMaxLength(ValidationLimits.Breed);
            entity.Property(post => post.IdentifyingDetails).HasMaxLength(ValidationLimits.IdentifyingDetails);
            entity.Property(post => post.Description).HasMaxLength(ValidationLimits.Description);
            entity.Property(post => post.LocationDescription).HasMaxLength(ValidationLimits.LocationDescription);

            entity.HasOne(post => post.Author)
                .WithMany(user => user.Posts)
                .HasForeignKey(post => post.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);

            // Feed (newest first, optionally by type) and the cursor (CreatedAt, Id).
            entity.HasIndex(post => new { post.Status, post.Type, post.CreatedAt, post.Id })
                .IsDescending(false, false, true, true);
            // My Reports.
            entity.HasIndex(post => new { post.AuthorId, post.CreatedAt, post.Id })
                .IsDescending(false, true, true);
            // Map: active posts inside the visible bounding box.
            entity.HasIndex(post => new { post.Status, post.Latitude, post.Longitude });

            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_Posts_Latitude", "[Latitude] BETWEEN -90 AND 90");
                table.HasCheckConstraint("CK_Posts_Longitude", "[Longitude] BETWEEN -180 AND 180");
                // Unknown species is only for Found posts.
                table.HasCheckConstraint("CK_Posts_LostSpeciesKnown",
                    $"[Type] <> '{nameof(PostType.Lost)}' OR [Species] <> '{nameof(AnimalSpecies.Unknown)}'");
                // Found posts have no name.
                table.HasCheckConstraint("CK_Posts_FoundHasNoName",
                    $"[Type] <> '{nameof(PostType.Found)}' OR [AnimalName] IS NULL");
                // ResolvedAt is set exactly when the post is Resolved.
                table.HasCheckConstraint("CK_Posts_ResolvedAt",
                    $"([Status] = '{nameof(PostStatus.Resolved)}' AND [ResolvedAt] IS NOT NULL) " +
                    $"OR ([Status] <> '{nameof(PostStatus.Resolved)}' AND [ResolvedAt] IS NULL)");
            });
        });

        modelBuilder.Entity<PostImage>(entity =>
        {
            entity.Property(image => image.BlobName).HasMaxLength(ValidationLimits.BlobName).IsRequired();
            entity.Property(image => image.ContentType).HasMaxLength(ValidationLimits.ContentType).IsRequired();

            entity.HasOne(image => image.Post)
                .WithMany(post => post.Images)
                .HasForeignKey(image => image.PostId)
                .OnDelete(DeleteBehavior.Cascade);

            // Loading a post's images in order; guarantees a single main image (SortOrder 0).
            entity.HasIndex(image => new { image.PostId, image.SortOrder }).IsUnique();

            entity.ToTable(table => table.HasCheckConstraint("CK_PostImages_SortOrder", "[SortOrder] >= 0"));
        });

        modelBuilder.Entity<Comment>(entity =>
        {
            entity.Property(comment => comment.Text).HasMaxLength(ValidationLimits.CommentText).IsRequired();

            entity.HasOne(comment => comment.Post)
                .WithMany(post => post.Comments)
                .HasForeignKey(comment => comment.PostId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(comment => comment.Author)
                .WithMany(user => user.Comments)
                .HasForeignKey(comment => comment.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);

            // Chronological comments of a post (cursor: CreatedAt, Id).
            entity.HasIndex(comment => new { comment.PostId, comment.CreatedAt, comment.Id });
        });

        modelBuilder.Entity<SavedPost>(entity =>
        {
            entity.HasKey(saved => new { saved.UserId, saved.PostId });

            entity.HasOne(saved => saved.User)
                .WithMany(user => user.SavedPosts)
                .HasForeignKey(saved => saved.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(saved => saved.Post)
                .WithMany(post => post.SavedByUsers)
                .HasForeignKey(saved => saved.PostId)
                .OnDelete(DeleteBehavior.Cascade);

            // "Saved" screen: a user's bookmarks, newest first (cursor: SavedAt, PostId).
            entity.HasIndex(saved => new { saved.UserId, saved.SavedAt, saved.PostId })
                .IsDescending(false, true, true);
        });

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.HasOne(notification => notification.Recipient)
                .WithMany(user => user.Notifications)
                .HasForeignKey(notification => notification.RecipientId)
                .OnDelete(DeleteBehavior.Cascade);

            // Two foreign keys into Posts: SQL Server allows only one cascading path per target
            // (SET NULL counts as cascading too), so the second one must be Restrict.
            entity.HasOne(notification => notification.Post)
                .WithMany()
                .HasForeignKey(notification => notification.PostId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(notification => notification.RelatedPost)
                .WithMany()
                .HasForeignKey(notification => notification.RelatedPostId)
                .OnDelete(DeleteBehavior.Restrict);

            // Notifications screen and unread badge (cursor: CreatedAt, Id).
            entity.HasIndex(notification => new { notification.RecipientId, notification.CreatedAt, notification.Id })
                .IsDescending(false, true, true);

            // One possible-match notification per (recipient, new post, recipient's matched report).
            // Filtered so other notification types (RelatedPostId may be NULL) aren't constrained.
            entity.HasIndex(notification => new { notification.RecipientId, notification.PostId, notification.RelatedPostId })
                .IsUnique()
                .HasFilter($"[Type] = '{nameof(NotificationType.PossibleMatch)}'");

            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_Notifications_PossibleMatchHasRelatedPost",
                    $"[Type] <> '{nameof(NotificationType.PossibleMatch)}' OR [RelatedPostId] IS NOT NULL");
                table.HasCheckConstraint("CK_Notifications_RelatedPostDiffers",
                    "[RelatedPostId] IS NULL OR [RelatedPostId] <> [PostId]");
            });
        });

        modelBuilder.Entity<Organization>(entity =>
        {
            entity.Property(organization => organization.Name).HasMaxLength(150).IsRequired();
            entity.Property(organization => organization.Address).HasMaxLength(250).IsRequired();
            entity.Property(organization => organization.City).HasMaxLength(100);
            entity.Property(organization => organization.Phone).HasMaxLength(40);
            entity.Property(organization => organization.Email).HasMaxLength(ValidationLimits.Email);
            entity.Property(organization => organization.Website).HasMaxLength(512);
            entity.Property(organization => organization.OpeningHours).HasMaxLength(200);

            // "Nearby" and the map: active organizations of a type inside a bounding box.
            entity.HasIndex(organization => new
            {
                organization.IsActive,
                organization.Type,
                organization.Latitude,
                organization.Longitude
            });

            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_Organizations_Latitude", "[Latitude] BETWEEN -90 AND 90");
                table.HasCheckConstraint("CK_Organizations_Longitude", "[Longitude] BETWEEN -180 AND 180");
            });
        });

        modelBuilder.Entity<AnalysisTicketClaim>(entity =>
        {
            // The key IS the single-use guarantee: the second insert for the same analysis fails.
            entity.HasKey(claim => claim.AnalysisId);
            entity.Property(claim => claim.AnalysisId).ValueGeneratedNever();

            entity.HasOne(claim => claim.Post)
                .WithMany()
                .HasForeignKey(claim => claim.PostId)
                .OnDelete(DeleteBehavior.Cascade);

            // One claim per post: looked up when a publish is replayed.
            entity.HasIndex(claim => claim.PostId).IsUnique();
        });

        modelBuilder.Entity<PostReport>(entity =>
        {
            entity.Property(report => report.Details).HasMaxLength(ValidationLimits.ReportDetails);

            entity.HasOne(report => report.Post)
                .WithMany(post => post.Reports)
                .HasForeignKey(report => report.PostId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(report => report.Reporter)
                .WithMany()
                .HasForeignKey(report => report.ReporterId)
                .OnDelete(DeleteBehavior.Restrict);

            // A user can report a given post only once.
            entity.HasIndex(report => new { report.PostId, report.ReporterId }).IsUnique();

            entity.ToTable(table => table.HasCheckConstraint("CK_PostReports_OtherNeedsDetails",
                $"[Reason] <> '{nameof(ReportReason.Other)}' OR [Details] IS NOT NULL"));
        });
    }
}
