using System.Net;
using System.Text;
using System.Text.Json;
using Biostox.Application.Catalogs;
using Biostox.Application.Common;
using Biostox.Application.Ingestion;
using Biostox.Domain.Catalogs;
using Biostox.Infrastructure.Catalogs;
using Biostox.Infrastructure.Ingestion;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.Explore;
using Biostox.Tests.Ingestion;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Biostox.Tests.Catalogs;

/// <summary>
/// bio.tools for Catalogs: the deterministic mapping over a recorded registry page (<c>Ingestion/Recorded/biotools-page.json</c>,
/// ten tools trimmed from a live response on 2026-12-07; registry metadata is CC BY 4.0), the adapter's paging, and
/// the writer's identities on PostgreSQL.
/// </summary>
public sealed class BioToolsTests
{
    private static readonly BioToolsVocabulary Vocabulary = new();
    private static readonly DateTimeOffset Now = Recorded.RecordedAt;

    private static IReadOnlyDictionary<string, CatalogDraft> Drafts()
    {
        using var page = JsonDocument.Parse(Recorded.Read("biotools-page.json"));
        return page.RootElement.GetProperty("list").EnumerateArray().Select(t => BioToolsRecords.Map(t, Vocabulary, Now))
            .OfType<CatalogDraft>().ToDictionary(d => d.ExternalId);
    }

    [Fact]
    public void Mapping_PlacesToolsByLicenceCostAndType_AndSkipsTheRest()
    {
        var drafts = Drafts();
        drafts.Keys.Should().BeEquivalentTo("19andme", "prodigy", "16s-itgdb", "2d-page", "flowvision", "npx_explore", "2dkd", "bioconductor-flowcut");
        Catalogs(drafts["19andme"]).Should().Equal("open-source-software");
        Catalogs(drafts["prodigy"]).Should().Equal("open-source-software");
        Catalogs(drafts["16s-itgdb"]).Should().Equal(["datasets"], "a non-commercial Creative Commons licence isn't open source, but it is a database");
        Catalogs(drafts["2d-page"]).Should().Equal("datasets");
        Catalogs(drafts["flowvision"]).Should().Equal("commercial-software");
        Catalogs(drafts["npx_explore"]).Should().Equal("commercial-software");
        Catalogs(drafts["2dkd"]).Should().Equal("open-source-software");
        // aurocch: free of charge with no licence; iblast: CC0-1.0, which OSI doesn't approve. Neither fits a catalog.
    }

    [Fact]
    public void Mapping_KeepsFactsAsPlainText_WithRegistryLinksAndEdamTags()
    {
        var drafts = Drafts();
        var prodigy = drafts["prodigy"];
        prodigy.Id.Should().Be("biotools-prodigy");
        prodigy.Origin.Should().Be(CatalogOrigins.BioTools);
        prodigy.ExternalKey.Should().Be(CatalogEntry.BioToolsKey);
        prodigy.Website.Should().Be("https://bianca.science.uu.nl/prodigy/");
        prodigy.License.Should().Be("Apache-2.0");
        prodigy.Organization.Should().NotBeNullOrEmpty();
        prodigy.Memberships[0].Tags.Should().Contain(["molecular-modeling", "molecular-interactions"]).And.OnlyHaveUniqueItems();
        prodigy.Sources.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Title = "PRODIGY in the bio.tools registry", Url = "https://bio.tools/prodigy", AccessedOn = "2024-11-24"
        });
        prodigy.UpdatedAt.Should().Be(new DateTimeOffset(2024, 11, 24, 15, 23, 3, 244, TimeSpan.Zero).AddTicks(590));

        drafts["2dkd"].Website.Should().Be("https://bio.tools/2dkd", "a plain-http homepage isn't upgraded; the registry page stands in");
        drafts["2d-page"].Website.Should().Be("https://bio.tools/2d-page");
        drafts["flowvision"].Memberships[0].Tags.Should().Contain("flow-cytometry");
        drafts["bioconductor-flowcut"].Memberships[0].Tags.Should().NotBeEmpty();
        drafts.Values.SelectMany(d => d.Memberships).Should().OnlyContain(m => m.Tags.Count > 0 && m.Tags.Count <= BioToolsRecords.MaxTags);
        drafts.Values.Should().OnlyContain(d => d.Description.Length > 0 && !d.Description.Any(char.IsControl));
    }

    [Fact]
    public void Mapping_RejectsMalformedRecords_AndCleansText()
    {
        Map("""{ "biotoolsID": "x", "name": "", "license": "MIT" }""").Should().BeNull();
        Map("""{ "biotoolsID": "../etc", "name": "X", "license": "MIT" }""").Should().BeNull();
        Map("""{ "name": "X", "license": "MIT" }""").Should().BeNull();
        Map("""[]""").Should().BeNull();

        var tool = Map("""
            { "biotoolsID": "Tool_X.2", "name": "  Tool\u0007 X  ", "description": "<b>Bold</b>\n\tclaim", "license": "GPL-3.0-or-later",
              "homepage": "javascript:alert(1)", "lastUpdate": "2999-01-01T00:00:00Z",
              "credit": [ { "name": "A Person", "typeEntity": "Person" }, { "name": "Lab Institute", "typeEntity": "Institute" } ] }
            """)!;
        tool.Id.Should().Be("biotools-tool-x-2");
        tool.Name.Should().Be("Tool X");
        tool.Description.Should().Be("<b>Bold</b> claim", "text stays text: it is shown escaped, never as HTML");
        tool.Website.Should().Be("https://bio.tools/Tool_X.2");
        tool.Organization.Should().Be("Lab Institute");
        tool.UpdatedAt.Should().Be(Now, "a date in the future isn't trusted");
        tool.Memberships.Single().Tags.Should().Equal(Vocabulary.FallbackTag);
        Map($$"""{ "biotoolsID": "y", "name": "Y", "license": "MIT", "description": "{{new string('d', 3000)}}" }""")!.Description
            .Should().HaveLength(CatalogEntry.MaxDescriptionLength).And.EndWith("…");
        Map("""{ "biotoolsID": "z", "name": "Z", "toolType": ["Library", "Database portal"], "license": "MIT" }""")!
            .Memberships.Select(m => m.CatalogId).Should().Equal("open-source-software", "datasets");
    }

    /// <summary>The wave-2 review's hostile values (F2), at the bio.tools boundary: none fails the page or the store.</summary>
    [Fact]
    public void Mapping_CleansNulAndLoneSurrogates_AndNeverSplitsACharacter()
    {
        var tool = Map("""{ "biotoolsID": "w", "name": "W\ud800 \u0000tool", "license": "MIT\u0000", "toolType": ["Database portal\udc00"] }""")!;

        tool.Name.Should().Be("W\uFFFD tool");
        tool.License.Should().Be("MIT");
        var description = Map($$"""{ "biotoolsID": "v", "name": "V", "license": "MIT", "description": "{{new string('d', CatalogEntry.MaxDescriptionLength - 2)}}😀 and more" }""")!
            .Description;
        description.Should().EndWith("…");
        UntrustedText.IsClean(description).Should().BeTrue("the cut keeps a surrogate pair whole");
        var page = new BioToolsAdapter(Recorded.Client(_ => Recorded.Ok("")).Client, Recorded.Options(), Vocabulary, new TestClock(Now))
            .Parse("""{ "list": [ { "biotoolsID": "w", "name": "W\ud800", "license": "MIT" }, 7 ], "next": null }""", 1, 10, Now);
        page.Entries.Should().ContainSingle().Which.Name.Should().Be("W\uFFFD");
    }

    [Theory]
    [InlineData("MIT", true)]
    [InlineData("GPL-3.0", true)]
    [InlineData("GPL-3.0-or-later", true)]
    [InlineData("LGPL-2.1-only", true)]
    [InlineData("Apache-2.0+", true)]
    [InlineData("Artistic-2.0", true)]
    [InlineData("Unlicense", true)]
    [InlineData("CC0-1.0", false)]
    [InlineData("CC-BY-4.0", false)]
    [InlineData("Proprietary", false)]
    [InlineData("Not licensed", false)]
    [InlineData("Other", false)]
    [InlineData(null, false)]
    public void OpenSource_MeansAnOsiApprovedLicence(string? license, bool open) =>
        BioToolsRecords.IsOsiLicense(license).Should().Be(open);

    [Fact]
    public void Vocabulary_IsTheCommittedTable_AndRefusesBadEntries()
    {
        Vocabulary.TagOf("http://edamontology.org/topic_0622").Should().Be("genomics");
        Vocabulary.TagOf("http://edamontology.org/operation_0292").Should().Be("sequence-alignment");
        Vocabulary.TagOf("http://edamontology.org/topic_9999").Should().BeNull();
        Vocabulary.TagOf(null).Should().BeNull();
        foreach (var bad in new[]
        {
            """{ "revision": "x", "fallbackTag": "Bad Tag", "topics": { "topic_0622": { "tag": "genomics" } }, "operations": {} }""",
            """{ "revision": "x", "fallbackTag": "ok", "topics": { "topic_0622": { "tag": "Not a tag" } }, "operations": {} }""",
            """{ "revision": "x", "fallbackTag": "ok", "topics": { "nope": { "tag": "x" } }, "operations": {} }""",
            """{ "revision": "x", "fallbackTag": "ok", "topics": {}, "operations": {} }"""
        })
            FluentActions.Invoking(() => new BioToolsVocabulary(Encoding.UTF8.GetBytes(bad))).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task Adapter_BuildsItsOwnPages_AndFollowsOnlyTheNextOne()
    {
        var (client, handler) = Recorded.Client(_ => Recorded.Ok(Recorded.Read("biotools-page.json")));
        var adapter = new BioToolsAdapter(client, Recorded.Options(), Vocabulary, new TestClock(Now));
        var page = await adapter.FetchAsync(SourceCursor.Start, default);
        handler.Requests.Single().RequestUri!.ToString().Should().Be("https://bio.tools/api/t?format=json&page=1&per_page=100&sort=name&ord=asc");
        page.Drafts.Should().BeEmpty();
        page.Entries.Should().HaveCount(8);
        page.Should().BeEquivalentTo(new { Done = false, Next = new SourceCursor("2") }, o => o.ExcludingMissingMembers());

        await adapter.FetchAsync(new SourceCursor("not-a-page"), default);
        handler.Requests[^1].RequestUri!.Query.Should().Contain("page=1&", "a cursor it didn't write starts the sweep over");

        adapter.Parse("""{ "list": [], "next": null }""", 7, 10, Now).Should().BeEquivalentTo(new { Done = true, Next = (SourceCursor?)null },
            o => o.ExcludingMissingMembers());
        foreach (var (body, page2) in new[]
        {
            ("""{ "list": [], "next": "?page=9" }""", 7),
            ("""{ "list": [], "next": "https://elsewhere.example/?page=8" }""", 7),
            ("""{ "next": "?page=2" }""", 1),
            ("<html>maintenance</html>", 1),
            ("""{ "list": [{}, {}, {}] }""", 1)
        })
            FluentActions.Invoking(() => adapter.Parse(body, page2, 2, Now)).Should().Throw<SourceFetchException>()
                .Which.Code.Should().Be("invalid-response");
    }

    [Fact]
    public async Task Adapter_ReportsAFailingRegistry_WithoutItsUrl()
    {
        var (client, _) = Recorded.Client(_ => Recorded.Status(HttpStatusCode.ServiceUnavailable, "", TimeSpan.FromMinutes(20)));
        var adapter = new BioToolsAdapter(client, Recorded.Options(), Vocabulary, new TestClock(Now));
        var failure = (await FluentActions.Awaiting(() => adapter.FetchAsync(SourceCursor.Start, default)).Should().ThrowAsync<SourceFetchException>()).Which;
        failure.Code.Should().Be("http-503");
        failure.RetryAfter.Should().Be(TimeSpan.FromMinutes(20));
        failure.Message.Should().NotContain("http");
    }

    [PostgresFact]
    public async Task Writer_InsertsOnce_UpdatesChanges_AndLinksATheSameToolToItsReviewedEntry()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using (var db = world.Context())
            await new CatalogSeedImporter(db, new CatalogSeed(), NullLogger<CatalogSeedImporter>.Instance).ImportAsync();
        var drafts = Drafts().Values.ToList();
        var samtools = Draft("samtools", "SAMtools", "https://www.htslib.org", "open-source-software");
        var vega = Draft("vega", "VEGA", "https://vega.example.org/", "open-source-software");
        var sameHomepage = Draft("samtools-mirror", "SAMtools mirror", "https://htslib.org/", "open-source-software");

        await using (var db = world.Context())
            (await new CatalogWriter(db).UpsertAsync([.. drafts, samtools, vega, sameHomepage], default))
                .Should().Be(new CatalogWriteResult(Inserted: 10, Updated: 0, Linked: 1, Unchanged: 0));
        await using (var db = world.Context())
        {
            (await db.CatalogItems.SingleAsync(x => x.Id == "samtools")).BioToolsId.Should().Be("samtools", "the reviewed entry stands for the tool");
            (await db.CatalogItems.AnyAsync(x => x.Id == "biotools-samtools")).Should().BeFalse();
            (await db.CatalogItems.SingleAsync(x => x.Id == "biotools-vega")).Origin.Should().Be(CatalogOrigins.BioTools,
                "a software tool named like the Vega instrument is a separate entry");
            (await db.CatalogItems.SingleAsync(x => x.Id == "biotools-samtools-mirror")).Tier.Should().Be(1,
                "a second registry tool on the same homepage can't take the link another already has");
            (await db.CatalogItems.SingleAsync(x => x.Id == "biotools-prodigy")).BioToolsId.Should().Be("prodigy");
        }

        // Another registry id that folds to the same entry id doesn't take that entry over.
        await using (var db = world.Context())
            (await new CatalogWriter(db).UpsertAsync([Draft("VEGA", "Vega Two", "https://two.example.org/", "open-source-software")], default))
                .Should().Be(new CatalogWriteResult(0, 0, 0, Unchanged: 1));
        await using (var db = world.Context())
            (await db.CatalogItems.SingleAsync(x => x.Id == "biotools-vega")).Name.Should().Be("VEGA");

        // A second sweep changes nothing; a changed record updates its entry (which stays hidden if a curator hid it).
        await using (var db = world.Context())
            (await new CatalogWriter(db).UpsertAsync([.. drafts, samtools, vega, sameHomepage], default))
                .Should().Be(new CatalogWriteResult(0, 0, 0, Unchanged: 11));
        await using (var db = world.Context())
        {
            (await db.CatalogItems.SingleAsync(x => x.Id == "biotools-prodigy")).Hide();
            await db.SaveChangesAsync();
        }
        var changed = drafts.Single(d => d.ExternalId == "prodigy") with
        {
            Description = "A new description.",
            Memberships = [("open-source-software", ["structural-biology"]), ("datasets", ["reference-data"])]
        };
        await using (var db = world.Context())
            (await new CatalogWriter(db).UpsertAsync([changed], default)).Should().Be(new CatalogWriteResult(0, 1, 0, 0));
        await using (var db = world.Context())
        {
            var prodigy = await db.CatalogItems.Include(x => x.Memberships).SingleAsync(x => x.Id == "biotools-prodigy");
            prodigy.Description.Should().Be("A new description.");
            prodigy.Hidden.Should().BeTrue();
            prodigy.Memberships.OrderBy(m => m.Ordinal).Select(m => (m.CatalogId, m.Tags.Single()))
                .Should().Equal(("open-source-software", "structural-biology"), ("datasets", "reference-data"));
            prodigy.TagText.Should().Be("structural biology reference data");
        }
    }

    [PostgresFact]
    public async Task ARun_WritesEntriesWithTheCursor_AndReviewedEntriesListFirst()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using (var db = world.Context())
        {
            await new CatalogSeedImporter(db, new CatalogSeed(), NullLogger<CatalogSeedImporter>.Instance).ImportAsync();
            await new SourceLeases(db).EnsureAsync([BioToolsRecords.SourceKey], default);
        }
        var drafts = Drafts().Values.ToList();
        var source = new IngestionSource(new PagesAdapter(
            new SourcePage([], new SourceCursor("2"), false) { Entries = drafts.Take(5).ToList() },
            new SourcePage([], null, true) { Entries = drafts.Skip(5).ToList() }), TimeSpan.FromDays(7), 50);

        SourceRunResult? result;
        await using (var db = world.Context())
            result = await Runner(world, db).RunAsync(source, "test-worker", default);
        result!.Entries.Inserted.Should().Be(8);
        result.CaughtUp.Should().BeTrue();
        await using (var db = world.Context())
        {
            var state = await db.SourceStates.AsNoTracking().SingleAsync(s => s.Key == BioToolsRecords.SourceKey);
            state.ItemCount.Should().Be(8);
            state.Cursor.Should().BeNull("a finished sweep starts over from the first page next time");
            state.NextRunAt.Should().BeCloseTo(state.LastSuccessAt!.Value.AddDays(7), TimeSpan.FromSeconds(5));

            var store = new CatalogStore(db);
            var (total, reviewed) = await store.PageAsync(new CatalogCriteria(null, null, []), null, 100, default);
            total.Should().Be(151);
            var (_, rest) = await store.PageAsync(new CatalogCriteria(null, null, []), reviewed.NextCursor, 100, default);
            rest.NextCursor.Should().BeNull();
            var items = reviewed.Items.Concat(rest.Items).ToList();
            items.Should().HaveCount(151);
            items.Take(143).Should().OnlyContain(i => i.Origin != CatalogOrigins.BioTools);
            items.Skip(143).Should().OnlyContain(i => i.Origin == CatalogOrigins.BioTools);
        }
    }

    [PostgresFact]
    public async Task ABundledEntry_ReplacesTheBioToolsEntryForTheSameTool_KeepingItsLinkAndHide()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using (var db = world.Context())
        {
            await new CatalogWriter(db).UpsertAsync([Draft("samtools", "SAMtools", "https://www.htslib.org/", "open-source-software")], default);
            (await db.CatalogItems.SingleAsync(x => x.Id == "biotools-samtools")).Hide();
            await db.SaveChangesAsync();
        }
        await using (var db = world.Context())
            (await new CatalogSeedImporter(db, new CatalogSeed(), NullLogger<CatalogSeedImporter>.Instance).ImportAsync()).Should().Be(143);
        await using (var db = world.Context())
        {
            (await db.CatalogItems.AnyAsync(x => x.Id == "biotools-samtools")).Should().BeFalse();
            var samtools = await db.CatalogItems.SingleAsync(x => x.Id == "samtools");
            samtools.Origin.Should().Be(CatalogOrigins.BioDev);
            samtools.BioToolsId.Should().Be("samtools");
            samtools.Hidden.Should().BeTrue();
            (await new CatalogWriter(db).UpsertAsync([Draft("samtools", "SAMtools", "https://www.htslib.org/", "open-source-software")], default))
                .Should().Be(new CatalogWriteResult(0, 0, 0, 1));
        }
    }

    private static IngestionRunner Runner(ExploreWorld world, IntelligenceDbContext db) =>
        new(db, world.Writer(db), new RuleClassifier(), new SourceLeases(db), new CatalogWriter(db), NullLogger<IngestionRunner>.Instance);

    private static CatalogDraft Draft(string native, string name, string website, string catalog) =>
        new(BioToolsRecords.IdOf(native), name, "A tool.", website, null, "MIT", [(catalog, ["genomics"])],
            [new CatalogSourceView($"{name} in the bio.tools registry", BioToolsRecords.RegistryUrl + native, "2026-12-01")],
            CatalogOrigins.BioTools, CatalogEntry.BioToolsKey, native, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));

    private static CatalogDraft? Map(string json)
    {
        using var document = JsonDocument.Parse(json);
        return BioToolsRecords.Map(document.RootElement, Vocabulary, Now);
    }

    private static IEnumerable<string> Catalogs(CatalogDraft draft) => draft.Memberships.Select(m => m.CatalogId);

    private sealed class PagesAdapter(params SourcePage[] pages) : ISourceAdapter
    {
        private readonly Queue<SourcePage> _pages = new(pages);

        public string Key => BioToolsRecords.SourceKey;

        public Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken) => Task.FromResult(_pages.Dequeue());
    }
}
