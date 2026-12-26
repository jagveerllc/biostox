using Biostox.Domain.Intelligence;
using Biostox.Domain.Markets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Biostox.Infrastructure.Intelligence.Configurations;

public sealed class MarketQuoteConfiguration : IEntityTypeConfiguration<MarketQuote>
{
    public void Configure(EntityTypeBuilder<MarketQuote> b)
    {
        b.ToTable("MarketQuotes");
        b.HasKey(x => x.Symbol);
        b.Property(x => x.Symbol).HasMaxLength(Issuer.MaxSymbolLength);
        b.Property(x => x.Price).HasPrecision(18, 6);
        b.Property(x => x.Change).HasPrecision(18, 6);
        b.Property(x => x.ChangePercent).HasPrecision(18, 6);
        b.Property(x => x.Currency).HasMaxLength(MarketQuote.MaxCurrencyLength);
        b.Property(x => x.Provider).HasMaxLength(MarketProviders.MaxNameLength).IsRequired();
        b.HasOne<Issuer>().WithOne().HasForeignKey<MarketQuote>(x => x.Symbol).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class MarketBarConfiguration : IEntityTypeConfiguration<MarketBar>
{
    public void Configure(EntityTypeBuilder<MarketBar> b)
    {
        b.ToTable("MarketBars");
        b.HasKey(x => new { x.Symbol, x.Date });
        b.Property(x => x.Symbol).HasMaxLength(Issuer.MaxSymbolLength);
        b.Property(x => x.Close).HasPrecision(18, 6);
        b.Property(x => x.Provider).HasMaxLength(MarketProviders.MaxNameLength).IsRequired();
        b.HasOne<Issuer>().WithMany().HasForeignKey(x => x.Symbol).OnDelete(DeleteBehavior.Cascade);
    }
}
