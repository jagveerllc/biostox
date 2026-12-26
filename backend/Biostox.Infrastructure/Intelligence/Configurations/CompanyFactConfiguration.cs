using Biostox.Domain.Markets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Biostox.Infrastructure.Intelligence.Configurations;

public sealed class CompanyFactConfiguration : IEntityTypeConfiguration<CompanyFactCache>
{
    public void Configure(EntityTypeBuilder<CompanyFactCache> b)
    {
        b.ToTable("CompanyFacts");
        b.HasKey(x => x.Cik);
        b.Property(x => x.Cik).HasMaxLength(10);
        b.Property(x => x.Facts).HasColumnType("jsonb");
        b.Property(x => x.CheckedAt);
    }
}
