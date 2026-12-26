using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>The development store on PostgreSQL: seed import, the writer, and Explore's SQL. Needs <c>BIOSTOX_TEST_POSTGRES</c>.</summary>
public sealed class ExploreStoreTests
{
    private static readonly IReadOnlyList<DiscoveryItem> SeedItems = ExploreWorld.Seed.Value.Items;

    [PostgresFact]
    public async Task SeedImport_IsIdempotent_RecomputesSubjectIds_AndLiveDataWins()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using (var db = world.Context())
        {
            var first = await world.Importer(db).ImportAsync();
            first.Should().BeEquivalentTo(new { Imported = 437, AlreadyPresent = 0, Issuers = SeedRecords.Issuers().Count, AliasesAdded = 0 });
            first.Linked.Should().Be(await db.Developments.CountAsync(d => d.SourceKey != ExploreSources.Curated &&
                d.Issuers.Any(i => i.Basis == IssuerBasis.Alias)), "bundled records whose sponsor or awardee is a directory company");
            first.Linked.Should().BeGreaterThan(0);
        }

        await using (var db = world.Context())
        {
            (await db.Developments.CountAsync()).Should().Be(437);
            var study = await db.Developments.Include(d => d.Issuers).Include(d => d.Subjects).SingleAsync(d => d.Id == "ctg-nct07911553");
            study.SourceKey.Should().Be("ctgov");
            study.NativeId.Should().Be("NCT07911553");
            study.FirstSeenAt.Should().Be(DateTimeOffset.Parse("2026-11-03T07:29:38.692451+00:00"));
            study.Issuers.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Symbol = "AZN", Basis = IssuerBasis.Curated, Role = "Lead sponsor" });
            study.FacetKeys.Should().Contain(["network", "markets", "c:AZN", "d:biopharma"]);
            var sponsor = SubjectKey.Id(SubjectKind.Organization, "AstraZeneca");
            study.Subjects.Should().Contain(s => s.SubjectId == sponsor && s.Relation == "Lead sponsor");
            (await db.Subjects.SingleAsync(s => s.Id == sponsor)).Label.Should().Be("AstraZeneca");
            (await db.Database.SqlQueryRaw<int>(
                "SELECT count(*)::int AS \"Value\" FROM \"Developments\" WHERE \"SearchVector\" @@ websearch_to_tsquery('english', 'astrazeneca AZN')")
                .SingleAsync()).Should().BeGreaterThan(0, "subject labels and issuer symbols are searchable");
        }

        // A source's newer version of a bundled study replaces its content and rule links, keeps its reviewed ones.
        var seeded = SeedRecords.Developments(ExploreWorld.Seed.Value).Single(d => d.Draft.Id == "ctg-nct07906626");
        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync([new(seeded.Draft with { Title = "Updated registry title" }, ExploreWorld.HeartClassification)]))
                .Should().Be(new DevelopmentWriteResult(0, 1, 0, 0, 0));
        await using (var db = world.Context())
        {
            var updated = await db.Developments.Include(d => d.Structures).SingleAsync(d => d.Id == "ctg-nct07906626");
            updated.Title.Should().Be("Updated registry title");
            updated.ChangedAt.Should().Be(world.Clock.GetUtcNow());
            updated.Structures.Select(s => (s.StructureId, s.Basis)).Should().BeEquivalentTo(
                [("heart", AssociationBasis.Rule), ("consumer-food", AssociationBasis.Curated)]);
            updated.FacetKeys.Should().Contain(["s:heart", "s:consumer-food", "l:body", "l:consumer"]).And.NotContain("s:lungs");
        }

        await using (var db = world.Context())
            (await world.Importer(db).ImportAsync()).Should().Be(new SeedImportResult(0, 437, 0));
        await using (var db = world.Context())
        {
            (await db.Developments.SingleAsync(d => d.Id == "ctg-nct07906626")).Title.Should().Be("Updated registry title");
            await db.Developments.Where(d => d.Id == "nsf-2208133").ExecuteDeleteAsync();
            (await world.Importer(db).ImportAsync()).Should().Be(new SeedImportResult(1, 436, 0));
        }
    }

    [PostgresFact]
    public async Task Writer_InsertsOnce_UpdatesOnChange_SkipsOtherSources_AndRejectsInvalidDrafts()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var draft = ExploreWorld.StudyDraft("ctg-nct09999999", title: new string('T', 1500)) with
        {
            Places =
            [
                new DraftPlace("Boston, MA", 42.36005, -71.05895, "Study site", "Site", "locations[0]", "exact"),
                new DraftPlace("Nowhere", 91, 0, "Study site", "Site", "locations[1]", "exact"),
                new DraftPlace("Guessed", 10, 10, "Study site", "Site", "locations[2]", "approximate")
            ]
        };
        var classified = new ClassifiedDraft(draft, ExploreWorld.HeartClassification);
        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync([classified])).Should().Be(new DevelopmentWriteResult(1, 0, 0, 0, 0));
        DateTimeOffset firstChange;
        await using (var db = world.Context())
        {
            var stored = await db.Developments.Include(d => d.Issuers).Include(d => d.Places).SingleAsync(d => d.Id == "ctg-nct09999999");
            stored.Title.Should().HaveLength(Development.MaxTitleLength);
            stored.Places.Should().ContainSingle().Which.PlaceKey.Should().Be("42.3601,-71.0590");
            stored.CellKeys.Should().Equal("42.4,-71.1");
            stored.Issuers.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Symbol = "ABBV", Basis = IssuerBasis.Alias, Role = "Lead sponsor" });
            stored.FacetKeys.Should().Contain(["globe", "markets", "c:ABBV", "s:heart", "l:body", "d:biopharma"]);
            firstChange = stored.ChangedAt;
        }

        world.Clock.Advance(TimeSpan.FromHours(1));
        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync([classified])).Should().Be(new DevelopmentWriteResult(0, 0, 1, 0, 0));
        await using (var db = world.Context())
            (await db.Developments.SingleAsync(d => d.Id == "ctg-nct09999999")).ChangedAt.Should().Be(firstChange);

        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync([classified with { Draft = draft with { Summary = "Now recruiting." } }]))
                .Should().Be(new DevelopmentWriteResult(0, 1, 0, 0, 0));
        await using (var db = world.Context())
        {
            var stored = await db.Developments.SingleAsync(d => d.Id == "ctg-nct09999999");
            stored.Summary.Should().Be("Now recruiting.");
            stored.ChangedAt.Should().Be(world.Clock.GetUtcNow());
            stored.FirstSeenAt.Should().Be(firstChange);
        }

        // Globe cells follow the places written: a moved place creates its cell and empties the old one.
        var remote = draft with { Summary = "Now recruiting.", Places = [new DraftPlace("Remote site", 10.12345, 10.12345, "Study site", "Site", "l", "exact")] };
        await using (var db = world.Context())
        {
            (await db.PlaceCells.SingleAsync(c => c.CellKey == "42.4,-71.1")).Places.Should().BeGreaterThan(0);
            await world.Writer(db).UpsertAsync([classified with { Draft = remote }]);
            (await db.PlaceCells.SingleAsync(c => c.CellKey == "10.1,10.1")).Should().BeEquivalentTo(
                new { Label = "Remote site", Latitude = 10.12345, Longitude = 10.12345, Places = 1 });
            await world.Writer(db).UpsertAsync([classified with { Draft = remote with { Places = [] } }]);
            (await db.PlaceCells.AnyAsync(c => c.CellKey == "10.1,10.1")).Should().BeFalse();
        }

        // An id that belongs to another source is left alone; unusable drafts are rejected.
        var curated = ExploreWorld.StudyDraft("evonik-rhamnolipid-production-2024") with { SourceKey = "feed:evonik" };
        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync([
                new(curated, DevelopmentClassification.None),
                new(ExploreWorld.StudyDraft("ctg-nct00000001") with { Id = "Bad Id" }, DevelopmentClassification.None),
                new(ExploreWorld.StudyDraft("ctg-nct00000002") with { Url = "javascript:alert(1)" }, DevelopmentClassification.None),
                new(ExploreWorld.StudyDraft("ctg-nct00000003") with { Title = " " }, DevelopmentClassification.None)
            ])).Should().Be(new DevelopmentWriteResult(0, 0, 0, 1, 3, "Bad Id: the id isn't a development id"));
        await using (var db = world.Context())
            (await db.Developments.SingleAsync(d => d.Id == "evonik-rhamnolipid-production-2024")).SourceKey.Should().Be("curated");
    }

    [PostgresFact]
    public async Task Writer_JoinsTheCallersTransaction_AndReclassifiesRuleLinksOnly()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using (var db = world.Context())
        {
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync();
                (await world.Writer(db).UpsertAsync([new(ExploreWorld.StudyDraft("ctg-nct08888888"), ExploreWorld.HeartClassification)]))
                    .Inserted.Should().Be(1);
                await transaction.RollbackAsync();
            });
        }
        await using (var db = world.Context())
            (await db.Developments.AnyAsync(d => d.Id == "ctg-nct08888888")).Should().BeFalse("the caller rolled its transaction back");

        // nsf-2208133 has a rule link (soil) and reviewed ones (agriculture, climate).
        var benches = new DevelopmentClassification(["tools"],
            [new DraftAssociation("lab-benches", "Research topic", "c", "e", "title", "bench")]);
        var revision = ExploreTaxonomy.ClassificationRevision;
        await using (var db = world.Context())
            (await world.Writer(db).ReclassifyAsync([new("nsf-2208133", benches, revision), new("missing", benches, revision)])).Should().Be(1);
        await using (var db = world.Context())
        {
            var award = await db.Developments.Include(d => d.Structures).SingleAsync(d => d.Id == "nsf-2208133");
            award.ClassificationRevision.Should().Be(revision);
            award.Structures.Select(s => s.StructureId).Should().BeEquivalentTo("lab-benches", "agriculture", "climate");
            award.Domains.Should().Contain("tools");
        }
        await using (var db = world.Context())
            (await world.Writer(db).ReclassifyAsync([new("nsf-2208133", DevelopmentClassification.None, revision)])).Should().Be(0,
                "it is already at that revision");

        // An unchanged draft over an older revision refreshes the classification without marking a change.
        var seeded = SeedRecords.Developments(ExploreWorld.Seed.Value).Single(d => d.Draft.Id == "nsf-2208133");
        DateTimeOffset changed;
        await using (var db = world.Context())
        {
            await db.Database.ExecuteSqlRawAsync("""UPDATE "Developments" SET "ClassificationRevision" = 1 WHERE "Id" = 'nsf-2208133'""");
            changed = (await db.Developments.SingleAsync(d => d.Id == "nsf-2208133")).ChangedAt;
        }
        world.Clock.Advance(TimeSpan.FromDays(1));
        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync([new(seeded.Draft, new(seeded.Domains, seeded.RuleAssociations))])).Updated.Should().Be(1);
        await using (var db = world.Context())
        {
            var award = await db.Developments.Include(d => d.Structures).SingleAsync(d => d.Id == "nsf-2208133");
            award.ClassificationRevision.Should().Be(ExploreTaxonomy.ClassificationRevision);
            award.ChangedAt.Should().Be(changed);
            award.Structures.Select(s => s.StructureId).Should().BeEquivalentTo("soil", "agriculture", "climate");
        }
    }

    [PostgresFact]
    public async Task Query_PagesInOrder_AndCountsFacetsInSql()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using var db = world.Context();
        var reader = ExploreWorld.Reader(db);
        var all = await world.CriteriaAsync(db, new ExploreFilters(Since: "all"));

        var counts = await reader.CountsAsync(all, default);
        counts.Total.Should().Be(437);
        counts.Facets.Lenses["network"].Should().Be(437);
        counts.Facets.Lenses["globe"].Should().Be(357);
        counts.Facets.Lenses["markets"].Should().Be(await db.Developments.CountAsync(d => d.Companies.Length > 0))
            .And.BeGreaterThan(54, "the 54 records with reviewed links, and those whose sponsor or awardee the directory knows");
        foreach (var lens in ExploreTaxonomy.StructureLenses)
            counts.Facets.Lenses[lens].Should().Be(SeedItems.Count(i => i.Associations.Any(a => ExploreTaxonomy.LensOf(a.StructureId) == lens)), lens);
        counts.Facets.Structures.Should().HaveCount(39);
        counts.Facets.Structures["brain"].Should().Be(SeedItems.Count(i => i.Associations.Any(a => a.StructureId == "brain")));
        counts.Facets.Domains.Should().HaveCount(8);
        counts.Facets.Domains["biopharma"].Should().Be(SeedItems.Count(i => i.Domains.Contains("biopharma")));
        counts.Facets.Companies.Should().Contain(new ExploreCompanyCount("AZN", "NYSE", "AstraZeneca PLC",
            SeedItems.Count(i => i.PublicCompanies?.Any(c => c.Symbol == "AZN") == true)));
        counts.Facets.Companies.Select(c => c.Count).Should().BeInDescendingOrder();

        var expected = SeedItems.OrderByDescending(i => i.Date, StringComparer.Ordinal).ThenBy(i => i.Id, StringComparer.Ordinal).Select(i => i.Id).ToList();
        var seen = new List<string>();
        ExploreCursor? after = null;
        do
        {
            var page = await reader.PageAsync(all, false, after, 100, default);
            seen.AddRange(page.Items.Select(i => i.Id));
            after = page.HasMore ? new ExploreCursor(page.Items[^1].Date, page.Items[^1].Id, 437, seen.Count) : null;
        } while (after is not null);
        seen.Should().Equal(expected);

        var first = (await reader.PageAsync(all, false, null, 1, default)).Items.Single();
        first.Should().BeEquivalentTo(new { Id = expected[0], Enriched = false });
        first.Summary.Length.Should().BeLessThanOrEqualTo(280);

        // Domain counts ignore the domain filter, so every chip stays selectable.
        var food = await reader.CountsAsync(await world.CriteriaAsync(db, new ExploreFilters(Since: "all", Domains: ["food"])), default);
        food.Total.Should().Be(SeedItems.Count(i => i.Domains.Contains("food")));
        food.Facets.Domains["biopharma"].Should().Be(counts.Facets.Domains["biopharma"]);
        food.Facets.Lenses["network"].Should().Be(food.Total);

        // Kinds: one facet each (zero for kinds with no records), any of them matches, and counts ignore the kinds filter.
        counts.Facets.Kinds.Keys.Should().Equal("ClinicalStudy", "ResearchAward", "Approval", "FdaDate", "Preprint", "Filing", "News", "Announcement");
        counts.Facets.Kinds["ResearchAward"].Should().Be(273);
        counts.Facets.Kinds["Approval"].Should().Be(0);
        var kinds = await reader.CountsAsync(await world.CriteriaAsync(db,
            new ExploreFilters(Since: "all", Kinds: ["Announcement", "ClinicalStudy", "Announcement"])), default);
        kinds.Total.Should().Be(SeedItems.Count(i => i.Kind is "ClinicalStudy" or "Announcement"));
        kinds.Facets.Kinds.Should().Equal(counts.Facets.Kinds);
        kinds.Facets.Domains["biopharma"].Should().Be(SeedItems.Count(i => i.Kind is "ClinicalStudy" or "Announcement" && i.Domains.Contains("biopharma")));
    }

    [PostgresFact]
    public async Task Filters_Intersect_AndUnknownValuesAreExploreFilterProblems()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using var db = world.Context();
        var reader = ExploreWorld.Reader(db);

        async Task<IReadOnlyList<string>> Ids(ExploreFilters filters) =>
            (await reader.PageAsync(await world.CriteriaAsync(db, filters), false, null, 100, default)).Items.Select(i => i.Id).ToList();

        (await Ids(new(Since: "all", Structure: "brain"))).Should().BeEquivalentTo(
            SeedItems.Where(i => i.Associations.Any(a => a.StructureId == "brain")).Select(i => i.Id));
        (await Ids(new(Since: "all", Company: "AZN"))).Should().BeEquivalentTo(
            SeedItems.Where(i => i.PublicCompanies?.Any(c => c.Symbol == "AZN") == true).Select(i => i.Id));
        (await Ids(new(Since: "all", Company: "ZZZZ"))).Should().BeEmpty("an unknown symbol is a valid filter with no matches");
        (await Ids(new(Since: "all", Q: "lymphoma"))).Should().Contain("ctg-nct07911553");
        (await Ids(new(Since: "all", Q: "lymphoma", Structure: "brain"))).Should().NotContain("ctg-nct07911553");
        var sponsor = SubjectKey.Id(SubjectKind.Organization, "AstraZeneca");
        (await Ids(new(Since: "all", Subject: sponsor))).Should().BeEquivalentTo(
            SeedItems.Where(i => i.Subjects.Any(s => s.Kind == "Organization" && SubjectKey.Normalize(s.Label) == "astrazeneca")).Select(i => i.Id));
        var point = SeedItems.First(i => i.Geography.Count > 0).Geography[0];
        var place = DevelopmentPlace.KeyFor(point.Latitude, point.Longitude, 4);
        (await Ids(new(Since: "all", Place: place))).Should().BeEquivalentTo(
            SeedItems.Where(i => i.Geography.Any(g => DevelopmentPlace.KeyFor(g.Latitude, g.Longitude, 4) == place)).Select(i => i.Id));
        var cutoff = world.Today.AddDays(-90).ToString("yyyy-MM-dd");
        (await reader.CountsAsync(await world.CriteriaAsync(db, new(Since: "90d")), default)).Total
            .Should().Be(SeedItems.Count(i => string.CompareOrdinal(i.Date, cutoff) >= 0));
        (await Ids(new())).Should().BeEquivalentTo(await Ids(new(Since: "all")), "all time is the default window");
        (await reader.CountsAsync(await world.CriteriaAsync(db, new()), default)).Total.Should().Be(SeedItems.Count);

        foreach (var (filters, name) in new (ExploreFilters, string)[]
                 {
                     (new(Structure: "imaginary"), "structure"),
                     (new(Domains: ["nope"]), "domains"),
                     (new(Kinds: ["Patent"]), "kinds"),
                     (new(Study: ["Phase9"]), "study"),
                     (new(Subject: "organization-0000000000000000"), "subject"),
                     (new(Place: "1.0000,1.0000"), "place"),
                     (new(Since: "2w"), "since")
                 })
            (await FluentActions.Awaiting(() => world.CriteriaAsync(db, filters)).Should().ThrowAsync<ExploreFilterException>())
                .Which.Filter.Should().Be(name);
    }

    [PostgresFact]
    public async Task StudyFilters_ComeFromTheRegistrysFields_AndCountEachGroupWithoutItsOwnChoice()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        static DevelopmentDraft Study(string id, string phase, string status, string sponsor, string treatment, params string[] headings) =>
            ExploreWorld.StudyDraft(id) with
            {
                Facts = new JsonObject
                {
                    [DevelopmentFacts.Phases] = new JsonArray(phase), [DevelopmentFacts.Status] = status, [DevelopmentFacts.SponsorClass] = sponsor,
                    [IngestionFacts.InterventionTypes] = new JsonArray(treatment),
                    [DevelopmentFacts.ConditionAncestors] = new JsonArray(headings.Select(h => (JsonNode)h).ToArray())
                }
            };
        var classifier = new RuleClassifier();
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync(new[]
            {
                Study("ctg-nct09400001", "PHASE3", "RECRUITING", "INDUSTRY", "DRUG", "D009369"),
                Study("ctg-nct09400002", "PHASE2", "COMPLETED", "INDUSTRY", "BIOLOGICAL", "D007154"),
                Study("ctg-nct09400003", "PHASE3", "RECRUITING", "NIH", "DRUG", "D009369", "D001941", "D012871"),
                Study("ctg-nct09400004", "EARLY_PHASE1", "WITHDRAWN", "OTHER", "BEHAVIORAL")
            }.Select(d => new ClassifiedDraft(d, ((IClassifier)classifier).Classify(d).Classification)).ToList());

        await using var context = world.Context();
        var reader = ExploreWorld.Reader(context);
        async Task<string[]> Ids(params string[] study) =>
            (await reader.PageAsync(await world.CriteriaAsync(context, new(Study: study)), false, null, 10, default)).Items.Select(i => i.Id[^1..]).ToArray();

        (await Ids("Phase3", "Phase2")).Should().Equal(["1", "2", "3"], "any value of one group matches");
        (await Ids("Phase3", "Company")).Should().Equal(["1"], "groups narrow each other");
        (await Ids("Company", "Drug", "Biologic")).Should().Equal("1", "2");
        (await Ids("Skin")).Should().BeEmpty("a breast cancer study isn't about the skin, though MeSH files it there");
        (await Ids("Stopped", "Institution", "OtherTreatment", "Phase1")).Should().Equal("4");

        var counts = (await reader.CountsAsync(await world.CriteriaAsync(context, new(Study: ["Phase3", "Company"])), default)).Facets.Study;
        counts.Keys.Should().Equal(StudyFilters.All.Select(f => f.Id));
        counts.Where(c => c.Value > 0).Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["Phase2"] = 1, ["Phase3"] = 1, ["Company"] = 1, ["Government"] = 1, ["Recruiting"] = 1, ["Drug"] = 1, ["Oncology"] = 1
        });
    }

    [PostgresFact]
    public async Task ALandscape_CountsStudiesByWhoRunsThemAndPhase_AndItsCellsAreWhatTheFiltersFind()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        static DevelopmentDraft Study(string id, string sponsor, string? partner, string drug, params string[] phases)
        {
            var draft = ExploreWorld.StudyDraft(id, sponsor: sponsor);
            draft.Facts[DevelopmentFacts.Phases] = new JsonArray(phases.Select(p => (JsonNode)p).ToArray());
            return draft with
            {
                Subjects = [.. draft.Subjects, new(SubjectKind.Intervention, drug, "Registered intervention"), new(SubjectKind.Intervention, "Placebo", "Registered intervention"),
                    .. partner is null ? Array.Empty<DraftSubject>() : [new(SubjectKind.Organization, partner, "Collaborator")]]
            };
        }
        var classifier = new RuleClassifier();
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync(new[]
            {
                Study("ctg-nct09500001", "Merck", "Merck", "Pembrolizumab", "PHASE1", "PHASE2"),
                Study("ctg-nct09500002", "Merck", null, "Pembrolizumab", "PHASE3"),
                Study("ctg-nct09500003", "Pfizer", "Merck", "Sotorasib", "PHASE3"),
                Study("ctg-nct09500004", "Medtronic", null, "Pacemaker", "NA")
            }.Select(d => new ClassifiedDraft(d, ((IClassifier)classifier).Classify(d).Classification)).ToList());

        await using var context = world.Context();
        var reader = ExploreWorld.Reader(context);
        var heart = SubjectKey.Id(SubjectKind.Condition, "Heart Failure");
        var merck = SubjectKey.Id(SubjectKind.Organization, "Merck");
        var criteria = await world.CriteriaAsync(context, new(Subject: heart));

        var companies = await reader.LandscapeAsync(criteria, SubjectKind.Organization, 2, default);
        companies.Studies.Should().Be(4);
        companies.Total.Should().Be(3, "the page holds two of three organizations");
        companies.Rows.Select(r => (r.Label, r.Studies, r.NoPhase)).Should().Equal(("Merck", 3, 0), ("Medtronic", 1, 1));
        companies.Rows[0].Phases.Should().Equal(new Dictionary<string, int> { ["Phase1"] = 1, ["Phase2"] = 1, ["Phase3"] = 2, ["Phase4"] = 0 },
            "a study in two phases counts in both, and one that names an organization twice counts once");

        (await reader.LandscapeAsync(criteria, SubjectKind.Intervention, 10, default)).Rows.Select(r => r.Label)
            .Should().Equal(["Pembrolizumab", "Pacemaker", "Sotorasib"], "placebo says nothing about a study");
        (await reader.LandscapeAsync(criteria, SubjectKind.Condition, 10, default)).Rows.Should().BeEmpty("the filter's own subject is no row");
        (await reader.LandscapeAsync(criteria with { Study = ["Phase4"] }, SubjectKind.Organization, 10, default)).Should()
            .BeEquivalentTo(new Landscape(0, 0, []));

        async Task<string[]> Ids(ExploreFilters filters) =>
            (await reader.PageAsync(await world.CriteriaAsync(context, filters), false, null, 10, default)).Items.Select(i => i.Id[^1..]).ToArray();
        (await Ids(new(Subject: heart, With: merck, Study: ["Phase3"]))).Should().Equal(["2", "3"], "the studies in a cell name both subjects");
        (await Ids(new(With: SubjectKey.Id(SubjectKind.Intervention, "Sotorasib")))).Should().Equal("3");
        await FluentActions.Awaiting(() => world.CriteriaAsync(context, new(With: "organization-0000000000000000"))).Should()
            .ThrowAsync<ExploreFilterException>().Where(e => e.Filter == "with");
    }

    [PostgresFact]
    public async Task Funding_AddsUpAwardsByOrganization_AndKeepsTheAgenciesApart()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        static DevelopmentDraft Award(string id, int day, double? usd, string city, params string[] organizations) =>
            ExploreWorld.StudyDraft($"ctg-{id}", "Neural Repair") with
            {
                Id = id, Kind = DevelopmentKind.ResearchAward, SourceKey = id[..3], NativeId = id[4..], EventDate = new DateOnly(2026, 11, day),
                Facts = usd is null ? [] : new JsonObject { [DevelopmentFacts.Amount] = usd },
                Subjects = organizations.Select(o => new DraftSubject(SubjectKind.Organization, o, "Awardee")).ToList(),
                Places = city.Length == 0 ? [] : [new DraftPlace(city, 42.36, -71.06, "Awardee city", "Awardee", "org_city", "city")]
            };
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync(new[]
            {
                Award("nih-1", 3, 100_000, "Boston, MA", "Harbor University", "Harbor University"),
                Award("nih-2", 9, null, "Boston, MA", "Harbor University"),
                Award("nsf-3", 5, 700_000.5, "Salem, MA", "Harbor University", "Lake Institute"),
                Award("nih-4", 7, 900_000, "", "Lake Institute"),
                Award("nsf-5", 1, null, "Salem, MA", "Quiet College"),
                ExploreWorld.StudyDraft("ctg-nct09500001", "Neural Repair")
            }.Select(d => new ClassifiedDraft(d, DevelopmentClassification.None)).ToList());

        await using var context = world.Context();
        var reader = ExploreWorld.Reader(context);
        var now = world.Clock.GetUtcNow();
        var neural = await QueryFunding.CriteriaAsync(new(Q: "neural", Kinds: [nameof(DevelopmentKind.ClinicalStudy)]), reader, now, default);

        var funding = await reader.FundingAsync(neural, FundingSort.Awards, 2, default);
        (funding.Awards, funding.Total, funding.From, funding.Through).Should().Be((5, 3, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 9)),
            "studies aren't funding, and an award to two organizations counts once in all");
        funding.Nih.Should().Be(new FundingAmount(3, 2, 1_000_000m));
        funding.Nsf.Should().Be(new FundingAmount(2, 1, 700_000.5m));
        funding.Rows.Should().Equal(
            new FundingRow(SubjectKey.Id(SubjectKind.Organization, "Harbor University"), "Harbor University", "Boston, MA", 3, new(2, 1, 100_000m),
                new(1, 1, 700_000.5m), new(2026, 11, 9)),
            new FundingRow(SubjectKey.Id(SubjectKind.Organization, "Lake Institute"), "Lake Institute", "Salem, MA", 2, new(1, 1, 900_000m),
                new(1, 1, 700_000.5m), new(2026, 11, 7)));

        async Task<string[]> Ranked(FundingSort sort) => (await reader.FundingAsync(neural, sort, 10, default)).Rows.Select(r => r.Label).ToArray();
        (await Ranked(FundingSort.Nih)).Should().Equal("Lake Institute", "Harbor University", "Quiet College");
        (await Ranked(FundingSort.Nsf)).Should().Equal(["Harbor University", "Lake Institute", "Quiet College"], "an unknown amount comes last");
        var quiet = await QueryFunding.CriteriaAsync(new(Subject: SubjectKey.Id(SubjectKind.Organization, "Quiet College")), reader, now, default);
        (await reader.FundingAsync(quiet, FundingSort.Awards, 10, default)).Nsf.Should().Be(new FundingAmount(1, 0, null), "no amount isn't zero dollars");
        var none = await QueryFunding.CriteriaAsync(new(Q: "volcano"), reader, now, default);
        (await reader.FundingAsync(none, FundingSort.Awards, 10, default)).Should().BeEquivalentTo(new Funding(0, 0, new(0, 0, null), new(0, 0, null), null, null, []));
    }

    [PostgresFact]
    public async Task ASearch_ListsTheBestMatchesFirst_AndALensListsItsOwnRecords()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync(
            [
                new(ExploreWorld.StudyDraft("ctg-nct09500001", "A Study of a Vaccine", summary: "Includes people with lupus.")
                    with { EventDate = new DateOnly(2026, 11, 22), Places = [] }, DevelopmentClassification.None),
                new(ExploreWorld.StudyDraft("ctg-nct09500002", "CAR-T Cells for Lupus", summary: "Lupus nephritis.")
                    with { EventDate = new DateOnly(2026, 1, 5) }, ExploreWorld.HeartClassification)
            ]);

        await using var context = world.Context();
        var reader = ExploreWorld.Reader(context);
        var lupus = await world.CriteriaAsync(context, new(Q: "lupus"));
        var best = await reader.PageAsync(lupus, true, null, 1, default);
        best.Items.Single().Id.Should().Be("ctg-nct09500002");
        best.HasMore.Should().BeTrue();
        var rest = await reader.PageAsync(lupus, true, new ExploreCursor(best.Items[0].Date, best.Items[0].Id, 2, 1), 1, default);
        rest.Items.Single().Id.Should().Be("ctg-nct09500001");
        rest.HasMore.Should().BeFalse();
        (await reader.PageAsync(lupus, false, null, 2, default)).Items.Select(i => i.Id).Should().Equal("ctg-nct09500001", "ctg-nct09500002");

        foreach (var lens in new[] { "body", "globe" })
        {
            var own = lupus with { Lens = lens };
            (await reader.PageAsync(own, false, null, 2, default)).Items.Select(i => i.Id).Should().Equal("ctg-nct09500002");
            var counts = await reader.CountsAsync(own, default);
            counts.Total.Should().Be(1);
            counts.Facets.Lenses["network"].Should().Be(2, "the lens tabs count every lens");
        }
    }

    /// <summary>
    /// S2 F3: placebo, healthy volunteers and the like rank after every other subject in Network and never make a record
    /// related; nor does a feed's publisher. They stay stored, listed and usable as a filter.
    /// </summary>
    [PostgresFact]
    public async Task NonInformativeSubjects_RankLast_AndNeitherTheyNorPublishersMakeRecordsRelated()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        DraftSubject Sponsor(string name) => new(SubjectKind.Organization, name, "Lead sponsor");
        var placebo = new DraftSubject(SubjectKind.Intervention, "Placebo", "Registered intervention");
        var saline = new DraftSubject(SubjectKind.Intervention, "Placebo (0.9% sodium chloride)", "Registered intervention");
        var healthy = new DraftSubject(SubjectKind.Condition, "Healthy Volunteers", "Condition");
        var fda = new DraftSubject(SubjectKind.Organization, "U.S. Food and Drug Administration", DraftSubject.PublisherRelation);
        DevelopmentDraft Study(string id, params DraftSubject[] subjects) => ExploreWorld.StudyDraft(id) with { Subjects = subjects };
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync(new[]
            {
                Study("ctg-nct09300001", Sponsor("Acme Bio"), placebo, saline, healthy),
                Study("ctg-nct09300002", Sponsor("Beta Bio"), placebo, saline, healthy),
                Study("ctg-nct09300003", Sponsor("Gamma Bio"), placebo, healthy),
                Study("ctg-nct09300004", Sponsor("Acme Bio")),
                Study("ctg-nct09300005", fda),
                Study("ctg-nct09300006", fda)
            }.Select(d => new ClassifiedDraft(d, ExploreWorld.HeartClassification)).ToList());

        await using var context = world.Context();
        var reader = ExploreWorld.Reader(context);
        var all = await world.CriteriaAsync(context, new ExploreFilters());
        var ranked = await reader.SubjectsAsync(all, null, null, 0, 50, default);
        ranked.Items.Select(i => i.Label).Should().Equal("Acme Bio", "U.S. Food and Drug Administration", "Beta Bio", "Gamma Bio",
            "Healthy Volunteers", "Placebo", "Placebo (0.9% sodium chloride)");
        ranked.Total.Should().Be(7, "stoplisted subjects are still listed and counted");
        all.Unfiltered.Should().BeTrue();
        var year = await world.CriteriaAsync(context, new ExploreFilters(Since: "1y"));
        year.Unfiltered.Should().BeFalse();
        (await reader.SubjectsAsync(year, null, null, 0, 50, default)).Should().BeEquivalentTo(ranked, o => o.WithStrictOrdering(),
            "the unfiltered shortcut counts as the filtered query does");
        var placeboId = SubjectKey.Id(SubjectKind.Intervention, "Placebo");
        (await reader.CountsAsync(await world.CriteriaAsync(context, new ExploreFilters(Subject: placeboId)), default)).Total.Should().Be(3);

        (await reader.DevelopmentAsync("ctg-nct09300001", default))!.Related.Select(r => r.Id).Should().Equal(["ctg-nct09300004"],
            "the other studies share only placebo and healthy volunteers");
        (await reader.DevelopmentAsync("ctg-nct09300002", default))!.Related.Should().BeEmpty();
        (await reader.DevelopmentAsync("ctg-nct09300005", default))!.Related.Should().BeEmpty("a feed's publisher names every item of the feed");
        (await reader.DevelopmentAsync("ctg-nct09300005", default))!.Subjects.Should().ContainSingle(s => s.Relation == DraftSubject.PublisherRelation);
    }

    [Theory]
    [InlineData(SubjectKind.Intervention, "Placebo", true)]
    [InlineData(SubjectKind.Intervention, "  PLACEBO  ", true)]
    [InlineData(SubjectKind.Intervention, "Placebo to (S)-pindolol", true)]
    [InlineData(SubjectKind.Intervention, "Placebo-matching tablets", true)]
    [InlineData(SubjectKind.Intervention, "Matching placebo", true)]
    [InlineData(SubjectKind.Intervention, "Sham procedure", true)]
    [InlineData(SubjectKind.Intervention, "Standard of Care", true)]
    [InlineData(SubjectKind.Intervention, "No dose adjustment", true)]
    [InlineData(SubjectKind.Intervention, "Biospecimen Collection", true)]
    [InlineData(SubjectKind.Intervention, "Shampoo", false)]
    [InlineData(SubjectKind.Intervention, "Cyclophosphamide", false)]
    [InlineData(SubjectKind.Condition, "Healthy Volunteers", true)]
    [InlineData(SubjectKind.Condition, "Heart Failure", false)]
    [InlineData(SubjectKind.Organization, "Placebo", false)]
    public void TheStoplist_MatchesNormalizedLabels(SubjectKind kind, string label, bool stoplisted) =>
        SubjectStoplist.Contains(kind, label).Should().Be(stoplisted);

    [PostgresFact]
    public async Task SubjectsPlacesItemPagesAndSources_ReadTheStore()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using var db = world.Context();
        var reader = ExploreWorld.Reader(db);
        var all = await world.CriteriaAsync(db, new ExploreFilters(Since: "all"));

        var subjects = await reader.SubjectsAsync(all, null, null, 0, 20, default);
        subjects.Items.Should().HaveCount(20);
        subjects.Items.Select(s => s.Count).Should().BeInDescendingOrder();
        subjects.Total.Should().Be(subjects.KindCounts.Values.Sum());
        subjects.KindCounts.Keys.Should().Contain(["Organization", "Intervention"]);
        (await reader.SubjectsAsync(all, null, null, 20, 20, default)).Items.Select(s => s.Id).Should().NotIntersectWith(subjects.Items.Select(s => s.Id));
        var astra = await reader.SubjectsAsync(all, "astrazen", null, 0, 10, default);
        astra.Items.Should().Contain(s => s.Label == "AstraZeneca" && s.Kind == SubjectKind.Organization);
        (await reader.SubjectsAsync(all, "100%_", null, 0, 10, default)).Items.Should().BeEmpty("LIKE wildcards are literal");
        var interventions = await reader.SubjectsAsync(all, null, SubjectKind.Intervention, 0, 50, default);
        interventions.Items.Should().OnlyContain(s => s.Kind == SubjectKind.Intervention);
        interventions.Total.Should().Be(subjects.KindCounts["Intervention"]);

        (await db.PlaceCells.CountAsync()).Should().Be(await db.DevelopmentPlaces.Select(p => p.CellKey).Distinct().CountAsync());
        var places = await reader.PlacesAsync(all, 5000, default);
        places.Located.Should().Be(357);
        places.Cells.Should().NotBeEmpty().And.OnlyContain(c => c.Count > 0 && c.Label.Length > 0 && c.Latitude >= -90 && c.Latitude <= 90);
        places.Cells.Select(c => c.Count).Should().BeInDescendingOrder();
        places.Cells.Sum(c => c.Count).Should().BeGreaterThanOrEqualTo(357);
        var cell = places.Cells[0];
        var inCell = await reader.CellAsync(all, cell.Key, default);
        inCell.Should().NotBeEmpty().And.OnlyContain(p => p.Count > 0);
        inCell.Select(p => p.Key).Should().OnlyContain(k => ExploreFilterRules.PlaceKey().IsMatch(k));
        (await reader.PlacesAsync(await world.CriteriaAsync(db, new ExploreFilters(Since: "all", Structure: "brain")), 5000, default))
            .Located.Should().Be(SeedItems.Count(i => i.Geography.Count > 0 && i.Associations.Any(a => a.StructureId == "brain")));

        var page = (await reader.DevelopmentAsync("ctg-nct07911553", default))!;
        page.Kind.Should().Be(DevelopmentKind.ClinicalStudy);
        page.Facts.GetProperty("status").GetString().Should().Be("NOT_YET_RECRUITING");
        page.Subjects.Should().Contain(s => s.Label == "AstraZeneca" && s.Relation == "Lead sponsor" && s.Kind == SubjectKind.Organization);
        page.Companies.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Symbol = "AZN", Exchange = "NYSE", Basis = IssuerBasis.Curated });
        page.Related.Should().HaveCountLessThanOrEqualTo(6).And.NotContain(r => r.Id == page.Id).And.NotBeEmpty();
        var award = (await reader.DevelopmentAsync("nsf-2208133", default))!;
        award.Associations.Should().Contain(a => a.StructureId == "soil" && a.Basis == "rule" && a.MatchedText == "soils" && a.Lens == "ecosystem");
        award.Associations.Should().Contain(a => a.StructureId == "climate" && a.Basis == "curated");
        award.Places.Should().OnlyContain(p => p.Precision == "city");
        (await reader.DevelopmentAsync("ctg-unknown", default)).Should().BeNull();

        db.SourceStates.Add(SourceStateFailing(world.Clock.GetUtcNow()));
        await db.SaveChangesAsync();
        var sources = (await reader.SourcesAsync(world.Clock.GetUtcNow().AddDays(-1), default)).ToDictionary(s => s.Key);
        sources["curated"].ItemCount.Should().Be(24);
        sources["ctgov"].ItemCount.Should().Be(140);
        sources["ctgov"].State!.LastError.Should().Be("http-503: upstream unavailable");
        sources["ctgov"].NewLast24h.Should().Be(0, "the bundled records were first seen in November's capture");
    }

    private static SourceState SourceStateFailing(DateTimeOffset now)
    {
        var state = new SourceState("ctgov", now.AddHours(1));
        state.WithSuccess(now.AddHours(-30), 120, now.AddHours(-24));
        state.WithFailure(now.AddHours(-1), "http-503: upstream unavailable", now.AddHours(1));
        return state;
    }
}
