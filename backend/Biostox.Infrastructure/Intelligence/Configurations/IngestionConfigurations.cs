using Biostox.Domain.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Biostox.Infrastructure.Intelligence.Configurations;

public sealed class IngestionAiUsageConfiguration : IEntityTypeConfiguration<IngestionAiUsage>
{
    public void Configure(EntityTypeBuilder<IngestionAiUsage> b)
    {
        b.ToTable("IngestionAiUsage");
        b.HasKey(x => x.Day);
    }
}

public sealed class EnrichmentAttemptConfiguration : IEntityTypeConfiguration<EnrichmentAttempt>
{
    public void Configure(EntityTypeBuilder<EnrichmentAttempt> b)
    {
        b.ToTable("EnrichmentAttempts");
        b.HasKey(x => x.DevelopmentId);
        b.Property(x => x.DevelopmentId).HasMaxLength(Development.MaxIdLength);
        b.Property(x => x.ContentHash).HasMaxLength(64);
        b.Property(x => x.Outcome).HasMaxLength(EnrichmentAttempt.MaxOutcomeLength);
        b.HasOne<Development>().WithMany().HasForeignKey(x => x.DevelopmentId).OnDelete(DeleteBehavior.Cascade);
    }
}
