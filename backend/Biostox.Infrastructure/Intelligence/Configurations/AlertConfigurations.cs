using Biostox.Domain.Follows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Biostox.Infrastructure.Intelligence.Configurations;

/// <summary>Private Atom feeds: found by their secret's hash (unique), listed per person and workspace.</summary>
public sealed class AlertFeedConfiguration : IEntityTypeConfiguration<AlertFeed>
{
    public void Configure(EntityTypeBuilder<AlertFeed> b)
    {
        b.ToTable("AlertFeeds");
        b.HasKey(x => x.Id);
        b.Property(x => x.Kind).HasMaxLength(10).IsRequired();
        b.Property(x => x.Prefix).HasMaxLength(AlertFeed.PrefixLength).IsRequired();
        b.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => new { x.WorkspaceId, x.UserId });
        // Deleting a saved view deletes its feeds.
        b.HasIndex(x => new { x.WorkspaceId, x.ViewId });
    }
}
