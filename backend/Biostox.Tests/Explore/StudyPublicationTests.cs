using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>
/// A study's "Results published" (the PubMed source's articles): the writer's rules on PostgreSQL, the record page and
/// the Sources drawer's count, and the cleaning of PubMed's text. PostgreSQL tests need <c>BIOSTOX_TEST_POSTGRES</c>.
/// </summary>
public sealed class StudyPublicationTests
{
    private const string A = "ctg-nct90000001";
    private const string B = "ctg-nct90000002";
    private const string C = "ctg-nct90000003";
    private const string Award = "nih-r01hl000001";

    private static StudyPublicationDraft P(string id, string pmid, string title = "Results of the trial", string? journal = null,
        string? date = null, string? doi = null) => new(id, pmid, title, journal, date, doi);

    [PostgresFact]
    public async Task PublicationAlerts_SuppressEvidenceAcrossStudies_PreserveHistoryAndIgnoreReplays()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world, ExploreWorld.StudyDraft(A), ExploreWorld.StudyDraft(B));
        await using var db = world.Context();
        var writer = world.Writer(db);
        var baseline = new PublicationBatch([P(A, "21"), P(B, "21"), P(B, "22")], null);
        await writer.UpsertPublicationsAsync(baseline);
        await writer.UpsertPublicationsAsync(new PublicationBatch([], null));
        (await db.StudyPublications.CountAsync()).Should().Be(3);
        var notices = new PublicationBatch([], null)
        {
            Alerts = [new("21", PublicationWarning.ExpressionOfConcern)]
        };
        (await writer.UpsertPublicationsAsync(notices)).Changes.Should().Be(2);
        (await writer.UpsertPublicationsAsync(notices)).Changes.Should().Be(0);
        (await writer.UpsertPublicationsAsync(baseline)).Inserted.Should().Be(0);
        (await writer.UpsertPublicationsAsync(notices with
        {
            Alerts = [new("21", PublicationWarning.Retraction)]
        })).Changes.Should().Be(2);
        (await db.StudyPublications.IgnoreQueryFilters().CountAsync()).Should().Be(3);
        (await db.PublicationNotices.CountAsync()).Should().Be(2);
        (await db.DevelopmentChanges.CountAsync(c => c.Field == DevelopmentFacts.PublicationNotice)).Should().Be(4);
        (await ExploreWorld.Reader(db).DevelopmentAsync(A, default))!.Publications.Should().BeEmpty();
        (await ExploreWorld.Reader(db).DevelopmentAsync(B, default))!.Publications!.Select(p => p.Pmid).Should().Equal("22");
    }

    [PostgresFact]
    public async Task Articles_AreAddedToStoredStudies_AndOnlyArticlesNewToAStudyTheLastSweepAskedAbout_AreNews()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world, ExploreWorld.StudyDraft(A), ExploreWorld.StudyDraft(B),
            ExploreWorld.StudyDraft(Award) with { Kind = DevelopmentKind.ResearchAward, SourceKey = "nih" });
        world.Clock.Advance(TimeSpan.FromMinutes(1));

        // The source's first sweep: every article is stored, none is news.
        PublicationWriteResult first;
        await using (var db = world.Context())
            first = await world.Writer(db).UpsertPublicationsAsync(new PublicationBatch([
                P(A, "11", "An early title"), P(A, "11", "Results of A", "N Engl J Med", "2021-02-04", "10.1056/a"),
                P(B, "22", "Results of B"),
                P("ctg-nct90000009", "33"), P(Award, "44"), P(A, "0123"), P(A, "55", "  \u0007 ")
            ], ChangesFrom: null));
        first.Should().Be(new PublicationWriteResult(2, 0, 0, 4),
            "a study that isn't stored, a record that isn't a study, a bad PMID and an empty title are refused; the last copy of a duplicate wins");

        world.Clock.Advance(TimeSpan.FromMinutes(1));
        var sweepStarted = world.Clock.GetUtcNow();
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        await WriteAsync(world, ExploreWorld.StudyDraft(C));
        world.Clock.Advance(TimeSpan.FromMinutes(1));

        // The next sweep: A's new article is news; C was stored after that sweep began, so its article isn't; B's is an update.
        var longTitle = new string('x', 600);
        var second = new PublicationBatch([
            P(A, "66", longTitle, "The New England journal of medicine", "2026-11", "10.1056/b"), P(B, "22", "Results of B, corrected"), P(C, "77")
        ], sweepStarted);
        PublicationWriteResult written;
        await using (var db = world.Context())
            written = await world.Writer(db).UpsertPublicationsAsync(second);
        written.Should().Be(new PublicationWriteResult(2, 1, 1, 0));

        await using var check = world.Context();
        var change = await check.DevelopmentChanges.SingleAsync();
        change.Should().BeEquivalentTo(new { DevelopmentId = A, Field = DevelopmentFacts.ResultsPublished, Before = (string?)null });
        change.After.Should().HaveLength(DevelopmentChange.MaxValueLength).And.EndWith("… (The New England journal of medicine, 2026-11; PMID 66)");
        var added = await check.StudyPublications.SingleAsync(p => p.Pmid == "66");
        change.DetectedAt.Should().Be(added.FirstSeenAt, "the article and its history entry share the write's stamp");
        var newest = await check.Developments.MaxAsync(d => d.FirstSeenAt);
        change.DetectedAt.Should().BeAfter(newest, "stamped after everything stored, so New's marker never passes it");
        (await check.StudyPublications.SingleAsync(p => p.Pmid == "22")).Title.Should().Be("Results of B, corrected");

        var page = await ExploreWorld.Reader(check).DevelopmentAsync(A, default);
        page!.Publications!.Select(p => (p.Pmid, p.PublishedOn)).Should().Equal(("66", "2026-11"), ("11", "2021-02-04"));
        page.Publications![1].Should().BeEquivalentTo(new { Title = "Results of A", Journal = "N Engl J Med", Doi = "10.1056/a" });
        page.Changes!.Select(c => c.Field).Should().Equal(DevelopmentFacts.ResultsPublished);
        (await ExploreWorld.Reader(check).DevelopmentAsync(Award, default))!.Publications.Should().BeNull();

        var sources = await ExploreWorld.Reader(check).SourcesAsync(world.Clock.GetUtcNow().AddDays(-1), default);
        sources.Single(s => s.Key == ExploreSources.PubMedKey).Should().BeEquivalentTo(new { ItemCount = 4, NewLast24h = 0 },
            "nothing is new before the source's first sweep has finished");

        // The same page again: nothing new, nothing changed.
        await using (var db = world.Context())
            (await world.Writer(db).UpsertPublicationsAsync(second)).Should().Be(new PublicationWriteResult(0, 0, 0, 0));
        (await check.DevelopmentChanges.CountAsync()).Should().Be(1);

        // The PubMed source's directory: stored studies in id order, never other records.
        await using var services = new ServiceCollection().AddScoped(_ => world.Context()).BuildServiceProvider();
        var directory = new StoredStudies(services.GetRequiredService<IServiceScopeFactory>());
        (await directory.NextAsync(null, 2, default)).Should().Equal(new StoredStudy(A, "NCT90000001"), new StoredStudy(B, "NCT90000002"));
        (await directory.NextAsync(B, 10, default)).Should().Equal(new StoredStudy(C, "NCT90000003"));
        (await directory.NextAsync(C, 10, default)).Should().BeEmpty();
    }

    [PostgresFact]
    public async Task Directory_MalformedStoredIdsDoNotShortenAPageOrHideLaterStudies()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world, ExploreWorld.StudyDraft("ctg-nct001"), ExploreWorld.StudyDraft("ctg-nct0012345x"),
            ExploreWorld.StudyDraft(A), ExploreWorld.StudyDraft(B), ExploreWorld.StudyDraft(C));
        await using var services = new ServiceCollection().AddScoped(_ => world.Context()).BuildServiceProvider();
        var directory = new StoredStudies(services.GetRequiredService<IServiceScopeFactory>());

        (await directory.NextAsync(null, 2, default)).Should().Equal(new StoredStudy(A, "NCT90000001"), new StoredStudy(B, "NCT90000002"));
        (await directory.NextAsync(B, 2, default)).Should().Equal(new StoredStudy(C, "NCT90000003"));
    }

    [Theory]
    [InlineData("2021", "2021")]
    [InlineData("2021-02", "2021-02")]
    [InlineData("2021-02-04", "2021-02-04")]
    [InlineData("2021-13", null)]
    [InlineData("21-02-04", null)]
    [InlineData("2021-02-04T00:00", null)]
    public void Dates_AreKeptOnlyInTheirThreeShapes(string date, string? kept) =>
        StudyPublicationRows.Normalize(P(A, "1", date: date))!.PublishedOn.Should().Be(kept);

    [Fact]
    public void PubMedText_IsCleanedAndCut_AndBadDoisDropped()
    {
        var draft = StudyPublicationRows.Normalize(P(A, "1", "  Effect\u0000 of\n\n a  drug ", new string('j', 400), doi: "10.1/a b"))!;

        draft.Title.Should().Be("Effect of a drug");
        draft.Journal.Should().HaveLength(StudyPublication.MaxJournalLength);
        draft.Doi.Should().BeNull("a DOI has no spaces");
        StudyPublicationRows.Normalize(P(A, "1", doi: "doi:10.1/a"))!.Doi.Should().BeNull();
        StudyPublicationRows.Normalize(P(A, "1", doi: "10." + new string('1', 300)))!.Doi.Should().BeNull();
        StudyPublicationRows.Normalize(P(A, "1", doi: "10.1056/NEJMoa2035389"))!.Doi.Should().Be("10.1056/NEJMoa2035389");
        StudyPublicationRows.Normalize(P("", "1")).Should().BeNull();
    }

    [Fact]
    public void AHistoryLine_NamesTheArticleItsJournalDateAndPmid()
    {
        StudyPublicationRows.Describe(P(A, "33378609", "Efficacy and Safety of the mRNA-1273 SARS-CoV-2 Vaccine.", "N Engl J Med", "2020-12-30"))
            .Should().Be("Efficacy and Safety of the mRNA-1273 SARS-CoV-2 Vaccine. (N Engl J Med, 2020-12-30; PMID 33378609)");
        StudyPublicationRows.Describe(P(A, "1", "Results")).Should().Be("Results (PMID 1)");
    }

    private static async Task WriteAsync(ExploreWorld world, params DevelopmentDraft[] drafts)
    {
        await using var db = world.Context();
        await world.Writer(db).UpsertAsync(drafts.Select(d => new ClassifiedDraft(d, ExploreWorld.HeartClassification)).ToList());
    }
}
