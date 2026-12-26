using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Biostox.Infrastructure.Intelligence.Configurations;

/// <summary>Follows: one per list (a person's or the team's), workspace and target.</summary>
public sealed class FollowConfiguration : IEntityTypeConfiguration<Follow>
{
    public void Configure(EntityTypeBuilder<Follow> b)
    {
        b.ToTable("Follows");
        b.HasKey(x => x.Id);
        b.Property(x => x.TargetKind).HasMaxLength(20).IsRequired();
        b.Property(x => x.TargetId).HasMaxLength(Follow.MaxTargetIdLength).IsRequired();
        b.Property(x => x.Label).HasMaxLength(Follow.MaxLabelLength).IsRequired();
        b.HasIndex(x => new { x.WorkspaceId, x.UserId, x.TargetKind, x.TargetId }).IsUnique().AreNullsDistinct(false);
        // Deleting a saved view deletes everyone's follows of it.
        b.HasIndex(x => new { x.WorkspaceId, x.TargetKind, x.TargetId });
    }
}

public sealed class FeedReviewConfiguration : IEntityTypeConfiguration<FeedReview>
{
    public void Configure(EntityTypeBuilder<FeedReview> b)
    {
        b.ToTable("FeedReviews");
        b.HasKey(x => new { x.WorkspaceId, x.UserId, x.DevelopmentId, x.IsChange });
        b.Property(x => x.DevelopmentId).HasMaxLength(Development.MaxIdLength);
        b.HasOne<Development>().WithMany().HasForeignKey(x => x.DevelopmentId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.UserId);
    }
}

public sealed class FeedMarkerConfiguration : IEntityTypeConfiguration<FeedMarker>
{
    public void Configure(EntityTypeBuilder<FeedMarker> b)
    {
        b.ToTable("FeedMarkers");
        b.HasKey(x => new { x.WorkspaceId, x.UserId });
    }
}

/// <summary>A workspace's saved views; names unique per workspace ignoring case.</summary>
public sealed class SavedViewConfiguration : IEntityTypeConfiguration<SavedView>
{
    public void Configure(EntityTypeBuilder<SavedView> b)
    {
        b.ToTable("SavedViews");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(SavedView.MaxNameLength).IsRequired();
        b.Property(x => x.NormalizedName).HasMaxLength(SavedView.MaxNameLength).IsRequired();
        b.Property(x => x.Query).HasColumnType("jsonb").IsRequired();
        b.HasIndex(x => new { x.WorkspaceId, x.NormalizedName }).IsUnique();
    }
}
