using Biostox.Domain.Catalogs;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

namespace Biostox.Infrastructure.Intelligence.Configurations;

public sealed class CatalogEntryConfiguration : IEntityTypeConfiguration<CatalogEntry>
{
    /// <summary>
    /// The generated full-text column: name (A), organization and tags (B), description (C). The <c>simple</c>
    /// configuration keeps words as written, so a search word matches as a prefix of any word.
    /// </summary>
    public const string SearchVector = "SearchVector";

    public void Configure(EntityTypeBuilder<CatalogEntry> b)
    {
        b.ToTable("CatalogItems");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasMaxLength(CatalogEntry.MaxIdLength);
        b.Property(x => x.Name).HasMaxLength(CatalogEntry.MaxNameLength).IsRequired();
        b.Property(x => x.Description).HasMaxLength(CatalogEntry.MaxDescriptionLength).IsRequired();
        b.Property(x => x.Website).HasMaxLength(CatalogEntry.MaxUrlLength).IsRequired();
        b.Property(x => x.Organization).HasMaxLength(CatalogEntry.MaxOrganizationLength);
        b.Property(x => x.License).HasMaxLength(CatalogEntry.MaxLicenseLength);
        b.Property(x => x.Sources).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.Enrichment).HasColumnType("jsonb");
        b.Property(x => x.Origin).HasMaxLength(20).IsRequired();
        b.Property(x => x.ExternalIds).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.NormalizedWebsite).HasMaxLength(CatalogEntry.MaxUrlLength).IsRequired();
        b.Property(x => x.NormalizedName).HasMaxLength(CatalogEntry.MaxNameLength).IsRequired();
        b.Property(x => x.SortName).HasMaxLength(CatalogEntry.MaxNameLength).UseCollation("C").IsRequired();
        b.Property(x => x.TagText).HasMaxLength(CatalogEntry.MaxTagTextLength).IsRequired();
        b.Property<NpgsqlTsVector>(SearchVector).HasComputedColumnSql(
            """
            setweight(to_tsvector('simple'::regconfig, coalesce("Name", '')), 'A') || setweight(to_tsvector('simple'::regconfig, coalesce("Organization", '')), 'B') || setweight(to_tsvector('simple'::regconfig, coalesce("TagText", '')), 'B') || setweight(to_tsvector('simple'::regconfig, coalesce("Description", '')), 'C')
            """, stored: true);

        // The listing order (reviewed entries, then registry ones, each by name) and its keyset; identity lookups
        // (several entries may share a website); search.
        b.Ignore(x => x.BioToolsId);
        b.HasIndex(x => new { x.Tier, x.SortName, x.Id });
        b.HasIndex(x => x.NormalizedWebsite).HasMethod("hash");
        b.HasIndex(x => x.NormalizedName).HasMethod("hash");
        b.HasIndex(SearchVector).HasMethod("gin");
        b.HasIndex(x => x.Name).HasMethod("gin").HasOperators("gin_trgm_ops");

        b.HasMany(x => x.Memberships).WithOne().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Memberships).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class CatalogEntryMembershipConfiguration : IEntityTypeConfiguration<CatalogEntryMembership>
{
    public void Configure(EntityTypeBuilder<CatalogEntryMembership> b)
    {
        b.ToTable("CatalogMemberships");
        b.HasKey(x => new { x.ItemId, x.CatalogId });
        b.Property(x => x.ItemId).HasMaxLength(CatalogEntry.MaxIdLength);
        b.Property(x => x.CatalogId).HasMaxLength(CatalogEntryMembership.MaxCatalogIdLength);
        b.Property(x => x.Ordinal).ValueGeneratedNever();
        b.Property(x => x.Tags).IsRequired();
        b.HasIndex(x => x.CatalogId);
        b.HasIndex(x => x.Tags).HasMethod("gin");
    }
}

public sealed class CatalogSuggestionConfiguration : IEntityTypeConfiguration<CatalogSuggestion>
{
    public void Configure(EntityTypeBuilder<CatalogSuggestion> b)
    {
        b.ToTable("CatalogSuggestions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Name).HasMaxLength(CatalogSuggestion.MaxNameLength).IsRequired();
        b.Property(x => x.Url).HasMaxLength(CatalogSuggestion.MaxUrlLength).IsRequired();
        b.Property(x => x.CatalogId).HasMaxLength(CatalogEntryMembership.MaxCatalogIdLength).IsRequired();
        b.Property(x => x.Description).HasMaxLength(CatalogSuggestion.MaxDescriptionLength).IsRequired();
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.Property(x => x.Note).HasMaxLength(CatalogSuggestion.MaxNoteLength);
        b.Property(x => x.ItemId).HasMaxLength(CatalogEntry.MaxIdLength);
        b.Ignore(x => x.IsPending);
        b.HasIndex(x => new { x.SubmittedBy, x.CreatedAt });
        b.HasIndex(x => new { x.Status, x.CreatedAt, x.Id });
        b.HasIndex(x => x.WorkspaceId);
    }
}
