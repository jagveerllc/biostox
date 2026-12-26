using System.Net;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Biostox.Tests.Ingestion;

/// <summary>The scheduler's parts on PostgreSQL: leases on the database clock, page writes, failures, the seed merge.</summary>
public class IngestionStoreTests
{
    private const string Owner = "test-worker";

    [PostgresTheory]
    [InlineData("biorxiv")]
    [InlineData("medrxiv")]
    public async Task PreprintRevision_OnlyMovesForward_EvenAcrossOverlappingPages(string server)
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using var db = world.Context();
        var writer = world.Writer(db);
        const string doi = "10.1101/2026.11.20.123456";
        ClassifiedDraft Revision(string version, string title) => new(new DevelopmentDraft(
            DevelopmentIds.Preprint(server, doi), DevelopmentKind.Preprint, title, "Preprint", $"https://www.{server}.org/content/{doi}v{version}",
            server, server, doi, world.Today, new() { [DevelopmentFacts.Version] = version },
            new DraftEvidence("Preprint", "EditorialSummary", "title"), "License", [], []), DevelopmentClassification.None);

        var older = Revision("9", "Original");
        var newest = Revision("10", "Revision");
        (await writer.UpsertAsync([newest, older])).Inserted.Should().Be(1);
        (await db.Developments.SingleAsync()).Title.Should().Be("Revision");
        (await writer.UpsertAsync([older])).Skipped.Should().Be(1);
        (await writer.UpsertAsync([Revision("10", "Correction")])).Updated.Should().Be(1);
        (await db.Developments.SingleAsync()).Title.Should().Be("Correction");
        (await writer.UpsertAsync([Revision("11", "Latest")])).Changes.Should().Be(1);
        (await db.DevelopmentChanges.SingleAsync()).Should().BeEquivalentTo(new { Field = "version", Before = "10", After = "11" });
    }

    [PostgresFact]
    public async Task DuplicateTrialRevisions_KeepTheNewestDateWithinAPage()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using var db = world.Context();
        ClassifiedDraft Revision(string title, string updated)
        {
            var study = ExploreWorld.StudyDraft("ctg-nct10000001", title);
            study.Facts[DevelopmentFacts.LastUpdatedDate] = updated;
            return new(study, ExploreWorld.HeartClassification);
        }
        await world.Writer(db).UpsertAsync([Revision("Updated", "2026-11-24"), Revision("Older", "2026-11-23")]);
        (await db.Developments.SingleAsync()).Title.Should().Be("Updated");
    }

    private static IngestionRunner Runner(ExploreWorld world, IntelligenceDbContext db) =>
        new(db, world.Writer(db), new RuleClassifier(), new SourceLeases(db), new Biostox.Infrastructure.Catalogs.CatalogWriter(db),
            NullLogger<IngestionRunner>.Instance, world.Clock);

    private static IngestionSource Source(ISourceAdapter adapter, int maxPages = 50) => new(adapter, TimeSpan.FromHours(6), maxPages);

    private static async Task<SourceState> StateAsync(ExploreWorld world, string key)
    {
        await using var db = world.Context();
        return await db.SourceStates.AsNoTracking().SingleAsync(s => s.Key == key);
    }

    private static async Task MakeDueAsync(ExploreWorld world, string key)
    {
        await using var db = world.Context();
        await db.Database.ExecuteSqlAsync($"""UPDATE "SourceStates" SET "NextRunAt" = now() - interval '1 second' WHERE "Key" = {key}""");
    }

    [PostgresFact]
    public async Task ARun_WritesEachPageWithItsCursor_ThenWaitsItsInterval()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var adapter = new ScriptedAdapter("ctgov",
            new SourcePage([ExploreWorld.StudyDraft("ctg-nct09000001")], new SourceCursor("page-2"), false),
            new SourcePage([ExploreWorld.StudyDraft("ctg-nct09000002", title: "An Award About Nothing Biological")], new SourceCursor("since-2026-12-06"), true));
        await using (var db = world.Context())
            await new SourceLeases(db).EnsureAsync(["ctgov"], default);

        SourceRunResult? result;
        await using (var db = world.Context())
            result = await Runner(world, db).RunAsync(Source(adapter), Owner, default);

        result.Should().BeEquivalentTo(new { Pages = 2, CaughtUp = true, Error = (string?)null, Written = new { Inserted = 2 } });
        adapter.Cursors.Should().Equal(null, "page-2");
        var state = await StateAsync(world, "ctgov");
        state.Should().BeEquivalentTo(new { Cursor = "since-2026-12-06", LeaseOwner = (string?)null, LeaseExpiresAt = (DateTimeOffset?)null, LastError = (string?)null, ItemCount = 2 });
        state.NextRunAt.Should().BeCloseTo(state.LastSuccessAt!.Value.AddHours(6), TimeSpan.FromSeconds(5));
        await using (var db = world.Context())
        {
            var heart = await db.Developments.Include(d => d.Structures).SingleAsync(d => d.Id == "ctg-nct09000001");
            heart.Structures.Should().Contain(s => s.StructureId == "heart" && s.Basis == AssociationBasis.Rule && s.MatchedText == "Heart");
            heart.Domains.Should().Contain("biopharma");
            heart.ClassificationRevision.Should().Be(ExploreTaxonomy.ClassificationRevision);
            (await Runner(world, db).RunAsync(Source(adapter), Owner, default)).Should().BeNull("the source isn't due");
        }
    }

    /// <summary>
    /// S2 F8: a source's first run (its backfill, however many polls it takes) isn't "new in the last 24 h" in the
    /// Sources drawer; what a later run adds is.
    /// </summary>
    [PostgresFact]
    public async Task AFirstRunsBackfill_IsNotNew_ButWhatALaterRunAddsIs()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var adapter = new ScriptedAdapter("ctgov",
            new SourcePage([ExploreWorld.StudyDraft("ctg-nct09000011")], new SourceCursor("a"), false),
            new SourcePage([ExploreWorld.StudyDraft("ctg-nct09000012")], new SourceCursor("b"), true));
        async Task<ExploreSourceActivity> ActivityAsync()
        {
            await using var db = world.Context();
            return (await ExploreWorld.Reader(db).SourcesAsync(world.Clock.GetUtcNow().AddDays(-1), default)).Single(s => s.Key == "ctgov");
        }
        await using (var db = world.Context())
            await new SourceLeases(db).EnsureAsync(["ctgov"], default);

        await using (var db = world.Context())
            (await Runner(world, db).RunAsync(Source(adapter, maxPages: 1), Owner, default))!.CaughtUp.Should().BeFalse();
        (await StateAsync(world, "ctgov")).BackfilledAt.Should().BeNull("the first run hasn't caught up");
        (await ActivityAsync()).Should().BeEquivalentTo(new { ItemCount = 1, NewLast24h = 0 });

        await using (var db = world.Context())
            (await Runner(world, db).RunAsync(Source(adapter, maxPages: 1), Owner, default))!.CaughtUp.Should().BeTrue();
        var backfilled = (await StateAsync(world, "ctgov")).BackfilledAt;
        backfilled.Should().NotBeNull();
        (await ActivityAsync()).Should().BeEquivalentTo(new { ItemCount = 2, NewLast24h = 0 }, "both records are the backfill");

        adapter.Rewind(new SourcePage([ExploreWorld.StudyDraft("ctg-nct09000013")], new SourceCursor("c"), true));
        await MakeDueAsync(world, "ctgov");
        await using (var db = world.Context())
            (await Runner(world, db).RunAsync(Source(adapter), Owner, default))!.CaughtUp.Should().BeTrue();
        (await StateAsync(world, "ctgov")).BackfilledAt.Should().Be(backfilled, "only the first catch-up stamps it");
        (await ActivityAsync()).Should().BeEquivalentTo(new { ItemCount = 3, NewLast24h = 1 });
    }

    /// <summary>
    /// PubMed's first sweep adds articles to studies stored before it: they are its backfill too, even though the
    /// writer stamps them after every record (the e2e stack's drawer counted the first sweep's article as new).
    /// </summary>
    [PostgresFact]
    public async Task PubMedsFirstSweep_IsItsBackfill_ButAnArticleALaterSweepAddsIsNew()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        const string study = "ctg-nct09000021";
        async Task<ExploreSourceActivity> ActivityAsync()
        {
            await using var db = world.Context();
            return (await ExploreWorld.Reader(db).SourcesAsync(world.Clock.GetUtcNow().AddDays(-1), default)).Single(s => s.Key == "pubmed");
        }
        static SourcePage Articles(string pmid) => new([], new SourceCursor(pmid), true)
        {
            Publications = new PublicationBatch([new StudyPublicationDraft(study, pmid, $"Results {pmid}", null, "2026-11", null)], null),
        };
        await using (var db = world.Context())
            await new SourceLeases(db).EnsureAsync(["ctgov", "pubmed"], default);
        await using (var db = world.Context())
            await Runner(world, db).RunAsync(Source(new ScriptedAdapter("ctgov", new SourcePage([ExploreWorld.StudyDraft(study)], null, true))), Owner, default);

        var pubmed = new ScriptedAdapter("pubmed", Articles("101"));
        await using (var db = world.Context())
            (await Runner(world, db).RunAsync(Source(pubmed), Owner, default))!.CaughtUp.Should().BeTrue();
        (await ActivityAsync()).Should().BeEquivalentTo(new { ItemCount = 1, NewLast24h = 0 }, "the first sweep's article is the backfill");

        pubmed.Rewind(Articles("102"));
        await MakeDueAsync(world, "pubmed");
        await using (var db = world.Context())
            (await Runner(world, db).RunAsync(Source(pubmed), Owner, default))!.CaughtUp.Should().BeTrue();
        (await ActivityAsync()).Should().BeEquivalentTo(new { ItemCount = 2, NewLast24h = 1 });
    }

    [PostgresFact]
    public async Task ARunThatHitsItsPageLimit_ContinuesFromItsCursorOnTheNextPoll()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var adapter = new ScriptedAdapter("nih",
            new SourcePage([], new SourceCursor("a"), false), new SourcePage([], new SourceCursor("b"), false), new SourcePage([], new SourceCursor("c"), true));
        await using (var db = world.Context())
        {
            await new SourceLeases(db).EnsureAsync(["nih"], default);
            (await Runner(world, db).RunAsync(Source(adapter, maxPages: 2), Owner, default))!.CaughtUp.Should().BeFalse();
        }
        var state = await StateAsync(world, "nih");
        state.Cursor.Should().Be("b");
        state.NextRunAt.Should().BeCloseTo(state.LastSuccessAt!.Value, TimeSpan.FromSeconds(5), "an unfinished sweep is due again at once");

        await using (var db = world.Context())
            (await Runner(world, db).RunAsync(Source(adapter, maxPages: 2), Owner, default))!.CaughtUp.Should().BeTrue();
        adapter.Cursors.Should().Equal(null, "a", "b");
    }

    [PostgresFact]
    public async Task ARunThatUsesItsTime_StopsBetweenPages_AndContinuesOnTheNextPoll()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var adapter = new ScriptedAdapter("nih",
            new SourcePage([], new SourceCursor("a"), false), new SourcePage([], new SourceCursor("b"), false), new SourcePage([], new SourceCursor("c"), true))
        {
            Before = () => world.Clock.Advance(TimeSpan.FromMinutes(2)) // each page takes two minutes
        };
        var budgeted = Source(adapter) with { MaxRunTime = TimeSpan.FromMinutes(3) };
        await using (var db = world.Context())
        {
            await new SourceLeases(db).EnsureAsync(["nih"], default);
            (await Runner(world, db).RunAsync(budgeted, Owner, default))!.Should().BeEquivalentTo(new { Pages = 2, CaughtUp = false },
                "the second page ends past the budget, so the third waits for the next poll");
        }
        (await StateAsync(world, "nih")).Cursor.Should().Be("b");

        await using (var db = world.Context())
            (await Runner(world, db).RunAsync(budgeted, Owner, default))!.CaughtUp.Should().BeTrue("an unfinished sweep is due again at once");
        adapter.Cursors.Should().Equal(null, "a", "b");
    }

    [PostgresFact]
    public async Task AFailure_KeepsWrittenPages_RecordsTheError_AndBacksOffDoubling()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var failure = new SourceFetchException("http-503", "ClinicalTrials.gov answered HTTP 503.");
        var adapter = new ScriptedAdapter("ctgov", new SourcePage([ExploreWorld.StudyDraft("ctg-nct09000003")], new SourceCursor("page-2"), false))
            { Failure = failure };
        await using (var db = world.Context())
            await new SourceLeases(db).EnsureAsync(["ctgov"], default);

        await using (var db = world.Context())
            (await Runner(world, db).RunAsync(Source(adapter), Owner, default))!.Error.Should().Be("http-503");
        var first = await StateAsync(world, "ctgov");
        first.Should().BeEquivalentTo(new { Cursor = "page-2", LastError = "http-503: ClinicalTrials.gov answered HTTP 503.", LeaseOwner = (string?)null });
        first.LastSuccessAt.Should().BeNull();
        (first.NextRunAt - first.LastAttemptAt!.Value).Should().BeCloseTo(TimeSpan.FromMinutes(5), TimeSpan.FromSeconds(2));
        await using (var db = world.Context())
            (await db.Developments.AnyAsync(d => d.Id == "ctg-nct09000003")).Should().BeTrue("the page before the failure was written");

        await MakeDueAsync(world, "ctgov");
        adapter.Rewind(new SourcePage([], new SourceCursor("page-3"), false));
        adapter.Failure = new SourceFetchException("http-429", "ClinicalTrials.gov answered HTTP 429.", TimeSpan.FromHours(2));
        await using (var db = world.Context())
            await Runner(world, db).RunAsync(Source(adapter), Owner, default);
        var second = await StateAsync(world, "ctgov");
        (second.NextRunAt - second.LastAttemptAt!.Value).Should().BeCloseTo(TimeSpan.FromHours(2), TimeSpan.FromSeconds(2), "the source's Retry-After is longer");
        adapter.Cursors.Should().Equal([null, "page-2", "page-2", "page-3"], "the second run resumed from the stored cursor");
    }

    [PostgresFact]
    public async Task ALeaseIsHeldByOneWorker_UntilItExpires()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using var db = world.Context();
        var leases = new SourceLeases(db);
        await leases.EnsureAsync(["nsf"], default);

        (await leases.TryTakeAsync("nsf", "one", TimeSpan.FromMinutes(10), default)).Should().NotBeNull();
        (await leases.TryTakeAsync("nsf", "two", TimeSpan.FromMinutes(10), default)).Should().BeNull("one holds the lease");
        await leases.Invoking(l => l.AdvanceAsync("nsf", "two", "x", TimeSpan.FromMinutes(10), default)).Should().ThrowAsync<LeaseLostException>();

        await db.Database.ExecuteSqlAsync($"""UPDATE "SourceStates" SET "LeaseExpiresAt" = now() - interval '1 second' WHERE "Key" = 'nsf'""");
        (await leases.TryTakeAsync("nsf", "two", TimeSpan.FromMinutes(10), default))!.LeaseOwner.Should().Be("two", "an expired lease is free");
        await leases.Invoking(l => l.AdvanceAsync("nsf", "one", "x", TimeSpan.FromMinutes(10), default)).Should().ThrowAsync<LeaseLostException>(
            "the first worker lost it and can't write");
    }

    [PostgresFact]
    public async Task OneFailingSource_NeverStopsTheOthers()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var broken = new ScriptedAdapter("nih") { Failure = new InvalidOperationException("boom") };
        var working = new ScriptedAdapter("nsf", new SourcePage([], new SourceCursor("x"), true));
        var worker = new IngestionWorker(new Scopes(world), null!, world.Clock, NullLogger<IngestionWorker>.Instance);

        await worker.TickAsync([Source(broken), Source(working)], default);

        (await StateAsync(world, "nih")).LastError.Should().Be("failed: The run failed; see the worker's log.");
        (await StateAsync(world, "nsf")).Should().BeEquivalentTo(new { LastError = (string?)null, Cursor = "x" });
    }

    /// <summary>
    /// Sources run at once: a source that waits (a slow server, a long backfill) holds its own slot, never the others.
    /// Here nih can only finish once nsf has fetched; one at a time, it would wait out its timeout and fail.
    /// </summary>
    [PostgresFact]
    public async Task TheWorker_RunsSourcesAtOnce()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var nsfFetched = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new ScriptedAdapter("nih", new SourcePage([], new SourceCursor("n"), true))
        {
            BeforeAsync = () => nsfFetched.Task.WaitAsync(TimeSpan.FromSeconds(20))
        };
        var quick = new ScriptedAdapter("nsf", new SourcePage([], new SourceCursor("x"), true)) { Before = nsfFetched.SetResult };
        var worker = new IngestionWorker(new Scopes(world), null!, world.Clock, NullLogger<IngestionWorker>.Instance);

        await worker.TickAsync([Source(slow), Source(quick)], default);

        (await StateAsync(world, "nih")).Should().BeEquivalentTo(new { LastError = (string?)null, Cursor = "n" });
        (await StateAsync(world, "nsf")).Should().BeEquivalentTo(new { LastError = (string?)null, Cursor = "x" });
    }

    /// <summary>
    /// A live record whose id is in the bundled collection updates that development (one row, same source): its
    /// facts and rule links follow the source, and the reviewed links and issuers stay.
    /// </summary>
    [PostgresFact]
    public async Task LiveRecordsMergeWithTheBundledOnes()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var today = DateOnly.FromDateTime(Recorded.RecordedAt.UtcDateTime);
        var study = ClinicalTrialsAdapter.Parse(Recorded.Read("ctgov-seed-study.json"),
            ClinicalTrialsAdapter.Cursor.Starting(new(2020, 1, 1)), today).Drafts.Single();
        var award = NihReporterAdapter.Parse(Recorded.Read("nih-seed-award.json"), AwardWindow.Starting(today), today, Recorded.Gazetteer).Drafts.Single();
        var nsf = NsfAwardsAdapter.Parse(Recorded.Read("nsf-seed-award.json"), AwardWindow.Starting(today), 1, today, Recorded.Gazetteer).Drafts.Single();
        var ids = new[] { study.Id, award.Id, nsf.Id };
        ids.Should().Equal("ctg-nct07911553", "nih-11444918", "nsf-2702004");
        int before;
        await using (var db = world.Context())
        {
            before = await db.Developments.CountAsync();
            (await db.Developments.Where(d => ids.Contains(d.Id)).CountAsync()).Should().Be(3, "all three are bundled");
        }

        var adapter = new ScriptedAdapter("ctgov", new SourcePage([study], null, true));
        await using (var db = world.Context())
        {
            await new SourceLeases(db).EnsureAsync(["ctgov", "nih", "nsf"], default);
            await Runner(world, db).RunAsync(Source(adapter), Owner, default);
            await Runner(world, db).RunAsync(Source(new ScriptedAdapter("nih", new SourcePage([award], null, true))), Owner, default);
            var result = await Runner(world, db).RunAsync(Source(new ScriptedAdapter("nsf", new SourcePage([nsf], null, true))), Owner, default);
            result!.Written.Should().BeEquivalentTo(new { Inserted = 0, Updated = 1 });
        }

        await using (var db = world.Context())
        {
            (await db.Developments.CountAsync()).Should().Be(before, "a live record never duplicates a bundled one");
            var stored = await db.Developments.Include(d => d.Structures).Include(d => d.Issuers).Include(d => d.Subjects).Include(d => d.Places)
                .Where(d => ids.Contains(d.Id)).AsSplitQuery().ToDictionaryAsync(d => d.Id);
            stored.Values.Select(d => d.SourceKey).Should().BeEquivalentTo("ctgov", "nih", "nsf");
            stored.Values.Should().OnlyContain(d => d.ClassificationRevision == ExploreTaxonomy.ClassificationRevision);

            var trial = stored["ctg-nct07911553"];
            trial.Summary.Should().Contain("Status at the last update");
            trial.Issuers.Should().ContainSingle(i => i.Symbol == "AZN" && i.Basis == IssuerBasis.Curated, "the reviewed issuer link stays");
            trial.Subjects.Should().Contain(s => s.SubjectId == SubjectKey.Id(SubjectKind.Organization, "AstraZeneca") && s.Relation == "Lead sponsor");

            var oysters = stored["nsf-2702004"];
            oysters.Structures.Should().Contain(s => s.StructureId == "climate" && s.Basis == AssociationBasis.Curated, "the reviewed link stays")
                .And.Contain(s => s.StructureId == "climate" && s.Basis == AssociationBasis.Rule && s.MatchedText == "climate");
            oysters.Places.Should().ContainSingle().Which.Label.Should().Be("Kingston, RI, United States");

            var mitochondria = stored["nih-11444918"];
            mitochondria.Structures.Where(s => s.Basis == AssociationBasis.Rule).Select(s => s.StructureId)
                .Should().BeEquivalentTo("cell-genome", "cell-energy");
        }
    }

    [PostgresFact]
    public async Task BundledSourceRecords_AreReclassified_CuratedOnesAreLeftAlone()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using (var db = world.Context())
        {
            (await db.Developments.CountAsync(d => d.ClassificationRevision == SeedRecords.RuleRevision)).Should().Be(437);
            var reclassifier = new Reclassifier(db, world.Writer(db), new RuleClassifier(), ExploreWorld.Seed.Value);
            var total = 0;
            while (await reclassifier.RunBatchAsync(100, default) is var count and > 0)
                total += count;
            total.Should().Be(413);
        }

        await using (var db = world.Context())
        {
            (await db.Developments.CountAsync(d => d.SourceKey != ExploreSources.Curated && d.ClassificationRevision != ExploreTaxonomy.ClassificationRevision))
                .Should().Be(0);
            (await db.Developments.CountAsync(d => d.SourceKey == ExploreSources.Curated && d.ClassificationRevision == SeedRecords.RuleRevision))
                .Should().Be(24, "curated records have no rules to apply");
            var seedDiagnostics = ExploreWorld.Seed.Value.Items.Where(i => i.Id.StartsWith("ctg-") && i.Domains.Contains("diagnostics")).Select(i => i.Id).ToList();
            seedDiagnostics.Should().NotBeEmpty();
            (await db.Developments.Where(d => seedDiagnostics.Contains(d.Id)).ToListAsync())
                .Should().OnlyContain(d => d.Domains.Contains("diagnostics"), "intervention types come from the bundled extraction");
            var award = await db.Developments.Include(d => d.Structures).SingleAsync(d => d.Id == "nsf-2208133");
            award.Structures.Should().Contain(s => s.StructureId == "soil" && s.Basis == AssociationBasis.Rule)
                .And.Contain(s => s.StructureId == "climate" && s.Basis == AssociationBasis.Curated);
        }
    }

    /// <summary>
    /// Wave-2 review F2: a NUL in one title (PostgreSQL refuses it) failed the whole page, every retry, so the source
    /// never moved on. Text is cleaned now, and a draft the store still refuses is skipped and counted.
    /// </summary>
    [PostgresFact]
    public async Task OneHostileRecord_NeverHoldsUpItsPage()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var hostile = ExploreWorld.StudyDraft("ctg-nct09000001", title: "Gene therapy\0 study", sponsor: "Lone \ud800 Sponsor");
        hostile.Facts["status"] = "RECRUITING\0";
        hostile.Facts["bad\0key"] = new System.Text.Json.Nodes.JsonArray("a\u0001b");
        // Same source and native id as the next draft under another id: the store's unique index refuses it.
        var duplicate = ExploreWorld.StudyDraft("ctg-nct09000003") with { NativeId = "NCT09000002" };
        var adapter = new ScriptedAdapter("ctgov",
            new SourcePage([hostile, ExploreWorld.StudyDraft("ctg-nct09000002"), duplicate], new SourceCursor("next"), true, Skipped: 1));
        await using (var db = world.Context())
            await new SourceLeases(db).EnsureAsync(["ctgov"], default);

        SourceRunResult? result;
        await using (var db = world.Context())
            result = await Runner(world, db).RunAsync(Source(adapter), Owner, default);

        result.Should().BeEquivalentTo(new { Error = (string?)null, Skipped = 1, Written = new { Inserted = 2, Rejected = 1 } });
        (await StateAsync(world, "ctgov")).Cursor.Should().Be("next");
        await using (var db = world.Context())
        {
            var stored = await db.Developments.AsNoTracking().SingleAsync(d => d.Id == "ctg-nct09000001");
            stored.Title.Should().Be("Gene therapy study");
            stored.Facts.Should().Contain("\"status\": \"RECRUITING\"").And.Contain("\"badkey\": [\"ab\"]");
            (await db.Subjects.AnyAsync(x => x.Label == "Lone \uFFFD Sponsor")).Should().BeTrue();
            (await db.Developments.AnyAsync(d => d.Id == "ctg-nct09000003")).Should().BeFalse();
        }
    }

    /// <summary>The same for Catalogs (bio.tools): an entry the store refuses is skipped and counted, and the page's others are written.</summary>
    [PostgresFact]
    public async Task OneRefusedCatalogEntry_NeverHoldsUpItsPage()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        using var tool = System.Text.Json.JsonDocument.Parse("""{ "biotoolsID": "good", "name": "Good tool", "license": "MIT" }""");
        var good = Biostox.Application.Catalogs.BioToolsRecords.Map(tool.RootElement, new Biostox.Application.Catalogs.BioToolsVocabulary(),
            Recorded.RecordedAt)!;
        var refused = good with { Id = "biotools-bad", ExternalId = "bad", Name = "Bad\0 tool" };
        var adapter = new ScriptedAdapter("biotools", new SourcePage([], new SourceCursor("2"), true) { Entries = [refused, good] });
        await using (var db = world.Context())
            await new SourceLeases(db).EnsureAsync(["biotools"], default);

        SourceRunResult? result;
        await using (var db = world.Context())
            result = await Runner(world, db).RunAsync(Source(adapter), Owner, default);

        result.Should().BeEquivalentTo(new { Error = (string?)null, Skipped = 1, Entries = new { Inserted = 1 } });
        (await StateAsync(world, "biotools")).Cursor.Should().Be("2");
        await using (var db = world.Context())
            (await db.CatalogItems.Where(x => x.Origin == "biotools").Select(x => x.Id).ToListAsync()).Should().Equal("biotools-good");
    }

    /// <summary>Wave-2 review F2: a page token over 2,000 characters failed every cursor write; a NUL in a source's message failed the failure's own record.</summary>
    [PostgresFact]
    public async Task LongCursors_AndHostileErrorMessages_AreStored()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var cursor = (string)new ClinicalTrialsAdapter.Cursor(new(2026, 12, 1), new(2026, 9, 1), new string('a', 3000), null);
        var adapter = new ScriptedAdapter("ctgov", new SourcePage([ExploreWorld.StudyDraft("ctg-nct09000002")], new SourceCursor(cursor), false))
            { Failure = new SourceFetchException("source-error", "Upstream said\0 no \ud800" + new string('x', 2000)) };
        await using (var db = world.Context())
            await new SourceLeases(db).EnsureAsync(["ctgov"], default);

        await using (var db = world.Context())
            (await Runner(world, db).RunAsync(Source(adapter), Owner, default))!.Error.Should().Be("source-error");

        var state = await StateAsync(world, "ctgov");
        state.Cursor.Should().Be(cursor);
        state.LeaseOwner.Should().BeNull("the failure was recorded and the lease released");
        state.LastError.Should().StartWith("source-error: Upstream said no \uFFFDxxx").And.NotContain("\0");
        state.LastError!.Length.Should().BeLessThanOrEqualTo(SourceState.MaxErrorLength);
    }

    /// <summary>
    /// Wave-2 review F4: a reclassification computed from content read before another worker rewrote the row (and
    /// classified it at the current revision) overwrote the newer links. The writer re-checks under its lock.
    /// </summary>
    [PostgresFact]
    public async Task Reclassification_LeavesRowsRewrittenSinceItRead()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var revision = ExploreTaxonomy.ClassificationRevision;
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync([
                new(ExploreWorld.StudyDraft("ctg-nct09000003"), ExploreWorld.HeartClassification),
                new(ExploreWorld.StudyDraft("ctg-nct09000004"), ExploreWorld.HeartClassification)
            ]);
        await using (var db = world.Context())
            await db.Database.ExecuteSqlRawAsync("""UPDATE "Developments" SET "ClassificationRevision" = 1 WHERE "Id" = 'ctg-nct09000004'""");

        await using (var db = world.Context())
            (await world.Writer(db).ReclassifyAsync([
                new DevelopmentReclassification("ctg-nct09000003", DevelopmentClassification.None, revision),
                new DevelopmentReclassification("ctg-nct09000004", DevelopmentClassification.None, revision, "the hash it was computed from")
            ])).Should().Be(0);

        await using (var db = world.Context())
            (await db.Developments.Include(x => x.Structures).AsNoTracking().ToListAsync())
                .Should().OnlyContain(d => d.Structures.Any(s => s.StructureId == "heart"), "one is at the revision already, the other's content changed");
    }

    /// <summary>Returns scripted pages in order (and the cursor it was asked for), or throws <see cref="Failure"/> once they run out.</summary>
    private sealed class ScriptedAdapter(string key, params SourcePage[] pages) : ISourceAdapter
    {
        private readonly Queue<SourcePage> _pages = new(pages);

        public string Key => key;

        public Exception? Failure { get; set; }

        public List<string?> Cursors { get; } = [];

        public void Rewind(params SourcePage[] pages)
        {
            foreach (var page in pages)
                _pages.Enqueue(page);
        }

        /// <summary>Runs before each fetch.</summary>
        public Action? Before { get; init; }

        /// <summary>Awaited before each fetch.</summary>
        public Func<Task>? BeforeAsync { get; init; }

        public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
        {
            Cursors.Add(cursor.Value);
            Before?.Invoke();
            if (BeforeAsync is { } before)
                await before();
            if (_pages.TryDequeue(out var page))
                return page;
            throw Failure ?? new InvalidOperationException("No more pages scripted.");
        }
    }

    private sealed class Scopes(ExploreWorld world) : Microsoft.Extensions.DependencyInjection.IServiceScopeFactory
    {
        public Microsoft.Extensions.DependencyInjection.IServiceScope CreateScope() => new Scope(world);

        private sealed class Scope(ExploreWorld world) : Microsoft.Extensions.DependencyInjection.IServiceScope, IServiceProvider, IAsyncDisposable
        {
            private readonly IntelligenceDbContext _db = world.Context();

            public IServiceProvider ServiceProvider => this;

            public object? GetService(Type serviceType) =>
                serviceType == typeof(SourceLeases) ? new SourceLeases(_db)
                : serviceType == typeof(IngestionRunner) ? Runner(world, _db)
                : serviceType == typeof(Reclassifier) ? new Reclassifier(_db, world.Writer(_db), new RuleClassifier(), ExploreWorld.Seed.Value)
                : serviceType == typeof(SubjectNameJoiner) ? new SubjectNameJoiner(_db)
                : null;

            public void Dispose() => _db.Dispose();

            public ValueTask DisposeAsync() => _db.DisposeAsync();
        }
    }
}
