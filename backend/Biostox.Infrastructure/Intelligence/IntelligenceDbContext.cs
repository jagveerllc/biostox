using Biostox.Domain.Catalogs;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Markets;
using Biostox.Domain.Notes;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Intelligence;

/// <summary>
/// Common biotech data, shared by every workspace: the development store Explore reads (developments with their
/// structures, subjects, places and issuers), the issuers' cached quotes and daily closes, ingestion source state and
/// AI budget, the domain and therapeutic-family vocabulary, and Catalogs' entries and suggestions. Also the
/// workspace layer over it: personal follows and New markers, and workspace saved views, each keyed by its
/// workspace. Access checks are the application's.
/// </summary>
public sealed class IntelligenceDbContext(DbContextOptions<IntelligenceDbContext> options) : DbContext(options)
{
    public DbSet<Development> Developments => Set<Development>();
    public DbSet<DevelopmentStructure> DevelopmentStructures => Set<DevelopmentStructure>();
    public DbSet<DevelopmentChange> DevelopmentChanges => Set<DevelopmentChange>();
    public DbSet<PublicationNotice> PublicationNotices => Set<PublicationNotice>();
    public DbSet<StudyPublication> StudyPublications => Set<StudyPublication>();
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<SubjectName> SubjectNames => Set<SubjectName>();
    public DbSet<SubjectNameSuggestion> SubjectNameSuggestions => Set<SubjectNameSuggestion>();
    public DbSet<DevelopmentSubject> DevelopmentSubjects => Set<DevelopmentSubject>();
    public DbSet<DevelopmentPlace> DevelopmentPlaces => Set<DevelopmentPlace>();
    public DbSet<PlaceCell> PlaceCells => Set<PlaceCell>();
    public DbSet<Issuer> Issuers => Set<Issuer>();
    public DbSet<DevelopmentIssuer> DevelopmentIssuers => Set<DevelopmentIssuer>();
    public DbSet<MarketQuote> MarketQuotes => Set<MarketQuote>();
    public DbSet<MarketBar> MarketBars => Set<MarketBar>();
    public DbSet<SourceState> SourceStates => Set<SourceState>();
    public DbSet<IngestionAiUsage> IngestionAiUsage => Set<IngestionAiUsage>();
    public DbSet<EnrichmentAttempt> EnrichmentAttempts => Set<EnrichmentAttempt>();
    public DbSet<CurationReceipt> CurationReceipts => Set<CurationReceipt>();
    public DbSet<CatalogEntry> CatalogItems => Set<CatalogEntry>();
    public DbSet<CatalogEntryMembership> CatalogMemberships => Set<CatalogEntryMembership>();
    public DbSet<CatalogSuggestion> CatalogSuggestions => Set<CatalogSuggestion>();
    public DbSet<Follow> Follows => Set<Follow>();
    public DbSet<FeedReview> FeedReviews => Set<FeedReview>();
    public DbSet<FeedMarker> FeedMarkers => Set<FeedMarker>();
    public DbSet<SavedView> SavedViews => Set<SavedView>();
    public DbSet<AlertFeed> AlertFeeds => Set<AlertFeed>();
    public DbSet<RecordCard> RecordCards => Set<RecordCard>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CurationReceipt>().Property(c => c.Id).ValueGeneratedNever();
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.Entity<PublicationNotice>(b =>
        {
            b.HasKey(n => new { n.Pmid, n.Warning });
            b.Property(n => n.Pmid).HasMaxLength(StudyPublication.MaxPmidLength);
            b.Property(n => n.Warning).HasConversion<string>().HasMaxLength(32);
        });
        // Every evidence projection, including programs and assistant tools, reads the same eligible set.
        modelBuilder.Entity<StudyPublication>().HasQueryFilter(p => !PublicationNotices.Any(n => n.Pmid == p.Pmid));
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IntelligenceDbContext).Assembly,
            type => type.Namespace == typeof(IntelligenceDbContext).Namespace + ".Configurations");
    }
}
