using Biostox.Domain.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

namespace Biostox.Infrastructure.Intelligence.Configurations;

public sealed class DevelopmentConfiguration : IEntityTypeConfiguration<Development>
{
    /// <summary>The generated full-text column: title (A), summary (B), subjects and issuers (C), English stemming.</summary>
    public const string SearchVector = "SearchVector";

    /// <summary>
    /// The generated date a study is due, its primary completion or else its completion, or on which the FDA is to act. As the
    /// source writes it (2027-03 or 2027-03-31), so text order is date order.
    /// </summary>
    public const string Due = "Due";

    public void Configure(EntityTypeBuilder<Development> b)
    {
        b.ToTable("Developments");
        b.Property(x => x.IsBackfill).HasDefaultValue(false);
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasMaxLength(Development.MaxIdLength);
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(40);
        b.Property(x => x.Title).HasMaxLength(Development.MaxTitleLength).IsRequired();
        b.Property(x => x.Summary).HasMaxLength(Development.MaxSummaryLength).IsRequired();
        b.Property(x => x.Url).HasMaxLength(Development.MaxUrlLength).IsRequired();
        b.Property(x => x.Publisher).HasMaxLength(Development.MaxPublisherLength).IsRequired();
        b.Property(x => x.SourceKey).HasMaxLength(Development.MaxSourceKeyLength).IsRequired();
        b.Property(x => x.NativeId).HasMaxLength(Development.MaxNativeIdLength).IsRequired();
        b.Property(x => x.ContentHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.Facts).HasColumnType("jsonb").IsRequired();
        b.Property(x => x.Domains).IsRequired();
        b.Property(x => x.EvidenceText).HasMaxLength(Development.MaxEvidenceTextLength).IsRequired();
        b.Property(x => x.EvidenceKind).HasMaxLength(Development.MaxEvidenceKindLength).IsRequired();
        b.Property(x => x.EvidenceLocator).HasMaxLength(Development.MaxEvidenceLocatorLength).IsRequired();
        b.Property(x => x.License).HasMaxLength(Development.MaxLicenseLength).IsRequired();
        b.Property(x => x.Enrichment).HasColumnType("jsonb");
        b.Property(x => x.StructureIds).IsRequired();
        b.Property(x => x.Companies).IsRequired();
        b.Property(x => x.CellKeys).IsRequired();
        b.Property(x => x.FacetKeys).IsRequired();
        b.Property(x => x.SubjectText).HasMaxLength(Development.MaxSubjectTextLength).IsRequired();
        b.Property<NpgsqlTsVector>(SearchVector).HasComputedColumnSql(
            """
            setweight(to_tsvector('english'::regconfig, coalesce("Title", '')), 'A') || setweight(to_tsvector('english'::regconfig, coalesce("Summary", '')), 'B') || setweight(to_tsvector('english'::regconfig, coalesce("SubjectText", '')), 'C')
            """, stored: true);
        b.Property<string?>(Due).HasComputedColumnSql(
            """CASE "Kind" WHEN 'ClinicalStudy' THEN COALESCE("Facts"->>'primaryCompletionDate', "Facts"->>'completionDate') WHEN 'FdaDate' THEN "Facts"->>'dueDate' END""",
            stored: true);

        // Explore's order and keyset, and (with the INCLUDE columns) its counts and clusters without reading rows.
        b.HasIndex(x => new { x.EventDate, x.Id }).IsDescending(true, false)
            .IncludeProperties(x => new { x.FacetKeys, x.CellKeys });
        b.HasIndex(x => new { x.SourceKey, x.NativeId }).IsUnique();
        // New's order and keyset: each read finds the oldest development it examines on this index alone.
        b.HasIndex(x => new { x.FirstSeenAt, x.Id }).IsDescending(true, false);
        b.HasIndex(x => x.FacetKeys).HasMethod("gin");
        b.HasIndex(SearchVector).HasMethod("gin");
        // Calendar's window and order.
        b.HasIndex(Due, nameof(Development.Id)).HasFilter("\"Due\" IS NOT NULL");

        b.HasMany(x => x.Structures).WithOne().HasForeignKey(x => x.DevelopmentId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Subjects).WithOne().HasForeignKey(x => x.DevelopmentId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Places).WithOne().HasForeignKey(x => x.DevelopmentId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Issuers).WithOne().HasForeignKey(x => x.DevelopmentId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class DevelopmentStructureConfiguration : IEntityTypeConfiguration<DevelopmentStructure>
{
    public void Configure(EntityTypeBuilder<DevelopmentStructure> b)
    {
        b.ToTable("DevelopmentStructures");
        b.HasKey(x => new { x.DevelopmentId, x.StructureId, x.Basis });
        b.Property(x => x.DevelopmentId).HasMaxLength(Development.MaxIdLength);
        b.Property(x => x.StructureId).HasMaxLength(DevelopmentStructure.MaxStructureIdLength);
        b.Property(x => x.Basis).HasMaxLength(20);
        b.Property(x => x.Role).HasMaxLength(DevelopmentStructure.MaxRoleLength).IsRequired();
        b.Property(x => x.Context).HasMaxLength(DevelopmentStructure.MaxContextLength).IsRequired();
        b.Property(x => x.Explanation).HasMaxLength(DevelopmentStructure.MaxExplanationLength).IsRequired();
        b.Property(x => x.Locator).HasMaxLength(DevelopmentStructure.MaxLocatorLength).IsRequired();
        b.Property(x => x.MatchedText).HasMaxLength(DevelopmentStructure.MaxMatchedTextLength);
        b.HasIndex(x => x.StructureId);
    }
}

public sealed class SubjectConfiguration : IEntityTypeConfiguration<Subject>
{
    public void Configure(EntityTypeBuilder<Subject> b)
    {
        b.ToTable("Subjects");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasMaxLength(Subject.MaxIdLength);
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(40);
        b.Property(x => x.Label).HasMaxLength(Subject.MaxLabelLength).IsRequired();
        b.Property(x => x.NormalizedLabel).HasMaxLength(Subject.MaxLabelLength).IsRequired();
        b.HasIndex(x => x.NormalizedLabel);
        b.HasIndex(x => x.Label).HasMethod("gin").HasOperators("gin_trgm_ops");
        b.Property(x => x.SameAsId).HasMaxLength(Subject.MaxIdLength);
        b.HasOne<Subject>().WithMany().HasForeignKey(x => x.SameAsId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SubjectNameConfiguration : IEntityTypeConfiguration<SubjectName>
{
    public void Configure(EntityTypeBuilder<SubjectName> b)
    {
        b.ToTable("SubjectNames");
        b.HasKey(x => new { x.Kind, x.Key });
        // Lookup spans kinds. Explore also searches inside an alias.
        b.HasIndex(x => x.Key, "IX_SubjectNames_Key");
        b.HasIndex(x => x.Key, "IX_SubjectNames_Key_Trigram").HasMethod("gin").HasOperators("gin_trgm_ops");
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(40);
        b.Property(x => x.Key).HasMaxLength(SubjectName.MaxKeyLength);
        b.Property(x => x.SubjectId).HasMaxLength(Subject.MaxIdLength).IsRequired();
        b.Property(x => x.Label).HasMaxLength(Subject.MaxLabelLength).IsRequired();
        b.Property(x => x.Basis).HasMaxLength(20).IsRequired();
        b.HasOne<Subject>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class SubjectNameSuggestionConfiguration : IEntityTypeConfiguration<SubjectNameSuggestion>
{
    public void Configure(EntityTypeBuilder<SubjectNameSuggestion> b)
    {
        b.ToTable("SubjectNameSuggestions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(40);
        b.Property(x => x.Name).HasMaxLength(Subject.MaxLabelLength).IsRequired();
        b.Property(x => x.SubjectId).HasMaxLength(Subject.MaxIdLength).IsRequired();
        b.Property(x => x.SubjectLabel).HasMaxLength(Subject.MaxLabelLength).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(SubjectNameSuggestion.MaxReasonLength).IsRequired();
        b.Property(x => x.Model).HasMaxLength(SubjectNameSuggestion.MaxModelLength).IsRequired();
        b.Property(x => x.Status).HasMaxLength(20).IsRequired();
        b.HasIndex(x => new { x.Status, x.CreatedAt, x.Id }).IsDescending(false, true, true);
        b.HasIndex(x => new { x.Kind, x.Name }).IsUnique();
    }
}

public sealed class DevelopmentSubjectConfiguration : IEntityTypeConfiguration<DevelopmentSubject>
{
    public void Configure(EntityTypeBuilder<DevelopmentSubject> b)
    {
        b.ToTable("DevelopmentSubjects");
        b.HasKey(x => new { x.DevelopmentId, x.NameId, x.Relation });
        b.Property(x => x.DevelopmentId).HasMaxLength(Development.MaxIdLength);
        b.Property(x => x.NameId).HasMaxLength(Subject.MaxIdLength);
        b.Property(x => x.SubjectId).HasMaxLength(Subject.MaxIdLength);
        b.Property(x => x.Relation).HasMaxLength(DevelopmentSubject.MaxRelationLength);
        b.HasIndex(x => new { x.SubjectId, x.DevelopmentId });
        b.HasOne<Subject>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Subject>().WithMany().HasForeignKey(x => x.NameId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DevelopmentPlaceConfiguration : IEntityTypeConfiguration<DevelopmentPlace>
{
    public void Configure(EntityTypeBuilder<DevelopmentPlace> b)
    {
        b.ToTable("DevelopmentPlaces");
        b.HasKey(x => new { x.DevelopmentId, x.Ordinal });
        b.Property(x => x.DevelopmentId).HasMaxLength(Development.MaxIdLength);
        b.Property(x => x.Ordinal).ValueGeneratedNever();
        b.Property(x => x.Label).HasMaxLength(DevelopmentPlace.MaxLabelLength).IsRequired();
        b.Property(x => x.Role).HasMaxLength(DevelopmentPlace.MaxRoleLength).IsRequired();
        b.Property(x => x.Context).HasMaxLength(DevelopmentPlace.MaxContextLength).IsRequired();
        b.Property(x => x.Locator).HasMaxLength(DevelopmentPlace.MaxLocatorLength).IsRequired();
        b.Property(x => x.Precision).HasMaxLength(10).IsRequired();
        b.Property(x => x.PlaceKey).HasMaxLength(24).IsRequired();
        b.Property(x => x.CellKey).HasMaxLength(16).IsRequired();
        b.HasIndex(x => x.PlaceKey);
        b.HasIndex(x => x.Label).HasMethod("gin").HasOperators("gin_trgm_ops");
        b.HasIndex(x => new { x.CellKey, x.Label }).IncludeProperties(x => new { x.Latitude, x.Longitude });
    }
}

public sealed class PlaceCellConfiguration : IEntityTypeConfiguration<PlaceCell>
{
    public void Configure(EntityTypeBuilder<PlaceCell> b)
    {
        b.ToTable("PlaceCells");
        b.HasKey(x => x.CellKey);
        b.Property(x => x.CellKey).HasMaxLength(16);
        b.Property(x => x.Label).HasMaxLength(DevelopmentPlace.MaxLabelLength).IsRequired();
    }
}

public sealed class IssuerConfiguration : IEntityTypeConfiguration<Issuer>
{
    public void Configure(EntityTypeBuilder<Issuer> b)
    {
        b.ToTable("Issuers");
        b.HasKey(x => x.Symbol);
        b.Property(x => x.Symbol).HasMaxLength(Issuer.MaxSymbolLength);
        b.Property(x => x.Exchange).HasMaxLength(Issuer.MaxExchangeLength).IsRequired();
        b.Property(x => x.Name).HasMaxLength(Issuer.MaxNameLength).IsRequired();
        b.Property(x => x.IdentitySourceUrl).HasMaxLength(Issuer.MaxUrlLength).IsRequired();
        b.Property(x => x.Aliases).IsRequired();
        b.Property(x => x.Cik).HasMaxLength(Issuer.CikLength).IsFixedLength();
        b.HasIndex(x => x.Cik);
    }
}

public sealed class DevelopmentIssuerConfiguration : IEntityTypeConfiguration<DevelopmentIssuer>
{
    public void Configure(EntityTypeBuilder<DevelopmentIssuer> b)
    {
        b.ToTable("DevelopmentIssuers");
        b.HasKey(x => new { x.DevelopmentId, x.Symbol });
        b.Property(x => x.DevelopmentId).HasMaxLength(Development.MaxIdLength);
        b.Property(x => x.Symbol).HasMaxLength(Issuer.MaxSymbolLength);
        b.Property(x => x.Role).HasMaxLength(DevelopmentIssuer.MaxRoleLength).IsRequired();
        b.Property(x => x.SourceUrl).HasMaxLength(DevelopmentIssuer.MaxSourceUrlLength).IsRequired();
        b.Property(x => x.Locator).HasMaxLength(DevelopmentIssuer.MaxLocatorLength).IsRequired();
        b.Property(x => x.Basis).HasMaxLength(20).IsRequired();
        b.HasIndex(x => x.Symbol);
        b.HasOne<Issuer>().WithMany().HasForeignKey(x => x.Symbol).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SourceStateConfiguration : IEntityTypeConfiguration<SourceState>
{
    public void Configure(EntityTypeBuilder<SourceState> b)
    {
        b.ToTable("SourceStates");
        b.HasKey(x => x.Key);
        b.Property(x => x.Key).HasMaxLength(SourceState.MaxKeyLength);
        b.Property(x => x.LeaseOwner).HasMaxLength(SourceState.MaxLeaseOwnerLength);
        b.Property(x => x.LastError).HasMaxLength(SourceState.MaxErrorLength);
    }
}

/// <summary>
/// Tracked facts' changes: New reads the newest on <c>DetectedAt</c>, a record's page its own on
/// <c>(DevelopmentId, DetectedAt)</c>. They go with their development.
/// </summary>
public sealed class DevelopmentChangeConfiguration : IEntityTypeConfiguration<DevelopmentChange>
{
    public void Configure(EntityTypeBuilder<DevelopmentChange> b)
    {
        b.ToTable("DevelopmentChanges");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityAlwaysColumn();
        b.Property(x => x.DevelopmentId).HasMaxLength(Development.MaxIdLength).IsRequired();
        b.Property(x => x.Field).HasMaxLength(DevelopmentChange.MaxFieldLength).IsRequired();
        b.Property(x => x.Before).HasMaxLength(DevelopmentChange.MaxValueLength);
        b.Property(x => x.After).HasMaxLength(DevelopmentChange.MaxValueLength);
        b.HasOne<Development>().WithMany().HasForeignKey(x => x.DevelopmentId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.DetectedAt).IsDescending();
        b.HasIndex(x => new { x.DevelopmentId, x.DetectedAt });
    }
}

public sealed class StudyPublicationConfiguration : IEntityTypeConfiguration<StudyPublication>
{
    public void Configure(EntityTypeBuilder<StudyPublication> b)
    {
        b.ToTable("StudyPublications");
        b.HasKey(x => new { x.DevelopmentId, x.Pmid });
        b.Property(x => x.DevelopmentId).HasMaxLength(Development.MaxIdLength);
        b.Property(x => x.Pmid).HasMaxLength(StudyPublication.MaxPmidLength);
        b.Property(x => x.Title).HasMaxLength(StudyPublication.MaxTitleLength).IsRequired();
        b.Property(x => x.Journal).HasMaxLength(StudyPublication.MaxJournalLength);
        b.Property(x => x.PublishedOn).HasMaxLength(StudyPublication.MaxPublishedLength);
        b.Property(x => x.Doi).HasMaxLength(StudyPublication.MaxDoiLength);
        b.HasOne<Development>().WithMany().HasForeignKey(x => x.DevelopmentId).OnDelete(DeleteBehavior.Cascade);
        // The Sources drawer counts what arrived in the last day.
        b.HasIndex(x => x.FirstSeenAt);
    }
}
