using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Explore.Store;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Database;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Biostox.Tests.Explore;

/// <summary>A migrated Intelligence database (optionally with the bundled collection imported) and the store's parts.</summary>
internal sealed class ExploreWorld : IAsyncDisposable
{
    public static readonly Lazy<SeedCollection> Seed = new(() => new SeedCollection());

    private ExploreWorld(TemporaryDatabase database) => Database = database;

    public TemporaryDatabase Database { get; }

    public TestClock Clock { get; } = new(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));

    public DateOnly Today => DateOnly.FromDateTime(Clock.GetUtcNow().UtcDateTime);

    public static async Task<ExploreWorld> CreateAsync(bool seed = true)
    {
        var world = new ExploreWorld(TemporaryDatabase.Create());
        await using var db = world.Context();
        await db.Database.MigrateAsync();
        if (seed)
            await world.Importer(db).ImportAsync();
        return world;
    }

    public IntelligenceDbContext Context()
    {
        var options = new DbContextOptionsBuilder<IntelligenceDbContext>();
        options.UseNpgsql(Database.ConnectionString, BiostoxDatabase.Postgres<IntelligenceDbContext>);
        return new IntelligenceDbContext(options.Options);
    }

    public SeedImporter Importer(IntelligenceDbContext db, MarketsOptions? markets = null) =>
        new(db, Seed.Value, Options.Create(markets ?? new MarketsOptions()), NullLogger<SeedImporter>.Instance);

    public DevelopmentWriter Writer(IntelligenceDbContext db) => new(db, new IssuerDirectory(db), Clock);

    public static ExploreReader Reader(IntelligenceDbContext db) => new(db);

    public Task<ExploreCriteria> CriteriaAsync(IntelligenceDbContext db, ExploreFilters filters) =>
        ExploreFilterRules.ResolveAsync(filters, Reader(db), Today, CancellationToken.None);

    public static DevelopmentDraft StudyDraft(string id, string title = "A Study of a Gene Therapy in Adults With Heart Failure",
        string sponsor = "AbbVie", string summary = "Registry record.") => new(
        id, DevelopmentKind.ClinicalStudy, title, summary, $"https://clinicaltrials.gov/study/{id[4..].ToUpperInvariant()}",
        "ClinicalTrials.gov", "ctgov", id[4..].ToUpperInvariant(), new DateOnly(2026, 11, 20),
        new JsonObject { [DevelopmentFacts.Phases] = new JsonArray("PHASE2"), [DevelopmentFacts.Status] = "RECRUITING" },
        new DraftEvidence("Registry record.", "SourceRecord", "protocolSection"), "Public registry record.",
        [new DraftSubject(SubjectKind.Organization, sponsor, "Lead sponsor"), new DraftSubject(SubjectKind.Condition, "Heart Failure", "Condition")],
        [new DraftPlace("Boston, MA", 42.36005, -71.05895, "Study site", "Site", "locations[0]", "exact")]);

    public static DevelopmentClassification HeartClassification { get; } = new(["biopharma"],
        [new DraftAssociation("heart", "Study topic", "Named in the title.", "The source title explicitly names “Heart”.", "title", "Heart")]);

    public ValueTask DisposeAsync() => Database.DisposeAsync();
}

internal sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
