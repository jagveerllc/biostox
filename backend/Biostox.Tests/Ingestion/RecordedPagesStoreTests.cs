using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Biostox.Tests.Ingestion;

/// <summary>
/// Every recorded page of every development source, through its adapter, the rule classifier and the real writer on
/// PostgreSQL: each record the classifier keeps is stored (none rejected or skipped, so a writer check or a column
/// limit a source's data breaks shows here, not as silently missing records), a second write of the same page
/// changes nothing, and each stored row has its draft's kind, facets, company links and places.
/// </summary>
public class RecordedPagesStoreTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(Recorded.RecordedAt.UtcDateTime);

    public static TheoryData<string> Pages => new()
    {
        "ctgov", "nih", "nsf", "feed:fda-press-releases", "feed:nsf-news", "openfda", "openfda-devices", "biorxiv", "medrxiv",
        "sec", "sec-6k"
    };

    private static readonly Microsoft.Extensions.Options.IOptions<IngestionOptions> SecOptions =
        Recorded.Options(o => o.Sources.Sec.UserAgent = "Example Labs admin@example.org");

    private static async Task<IReadOnlyList<DevelopmentDraft>> DraftsAsync(string page)
    {
        var clock = new TestClock(Recorded.RecordedAt);
        SourceClient Client(string file, string type = "application/json") => Recorded.Client(_ => Recorded.Ok(Recorded.Read(file), type)).Client;
        FeedAdapter Feed(string name, string file) =>
            new(name, FeedOptions.Defaults()[name], Client(file, "application/rss+xml"), clock);

        return page switch
        {
            "ctgov" => ClinicalTrialsAdapter.Parse(Recorded.Read("ctgov-page.json"),
                new ClinicalTrialsAdapter.Cursor(new(2026, 12, 4), new(2026, 9, 8), null, null), Today).Drafts,
            "nih" => (await new NihReporterAdapter(Client("nih-page.json"), Recorded.Options(), clock, Recorded.Gazetteer)
                .FetchAsync(SourceCursor.Start, default)).Drafts,
            "nsf" => (await new NsfAwardsAdapter(Client("nsf-page.json"), Recorded.Options(), clock, Recorded.Gazetteer)
                .FetchAsync(SourceCursor.Start, default)).Drafts,
            "feed:fda-press-releases" => (await Feed("fda-press-releases", "fda-press-releases.xml").FetchAsync(SourceCursor.Start, default)).Drafts,
            "feed:nsf-news" => (await Feed("nsf-news", "nsf-news.xml").FetchAsync(SourceCursor.Start, default)).Drafts,
            "openfda" => (await new OpenFdaAdapter(Client("openfda-drugs.json"), Recorded.Options(), clock, Recorded.Gazetteer)
                .FetchAsync(new AwardWindow(new(2026, 11, 20), 30, OpenFdaAdapter.DrugsPart, 0).ToCursor(), default)).Drafts,
            "openfda-devices" => (await new OpenFdaAdapter(Client("openfda-devices.json"), Recorded.Options(), clock, Recorded.Gazetteer)
                .FetchAsync(new AwardWindow(new(2025, 1, 1), 30, OpenFdaAdapter.DevicesPart, 0).ToCursor(), default)).Drafts,
            "biorxiv" => (await new PreprintAdapter(ExploreSources.BioRxivKey, Client("biorxiv-page.json"), Recorded.Options(), clock)
                .FetchAsync(SourceCursor.Start, default)).Drafts,
            "medrxiv" => (await new PreprintAdapter(ExploreSources.MedRxivKey, Client("medrxiv-page.json"), Recorded.Options(), clock)
                .FetchAsync(SourceCursor.Start, default)).Drafts,
            "sec" => (await new SecFilingsAdapter(Client("sec-abbvie.json"), SecOptions, clock, new Filers(new Filer(AbbVieCik, "AbbVie Inc.")))
                .FetchAsync(SourceCursor.Start, default)).Drafts,
            "sec-6k" => (await new SecFilingsAdapter(Client("sec-novo-nordisk.json"), SecOptions, clock, new Filers(new Filer("0000353278", "Novo Nordisk A/S")))
                .FetchAsync(SourceCursor.Start, default)).Drafts,
            _ => throw new ArgumentOutOfRangeException(nameof(page), page, null)
        };
    }

    /// <summary>
    /// Per page: the kind its records have, whether an organization in them is in an issuer relation (a study's lead
    /// sponsor or collaborator, an award's awardee, an approval's sponsor or applicant; not a preprint author's
    /// institution or a feed), and whether some of them are placed on the globe.
    /// </summary>
    public static TheoryData<string, DevelopmentKind, bool, bool> Expectations => new()
    {
        { "ctgov", DevelopmentKind.ClinicalStudy, true, true },
        { "nih", DevelopmentKind.ResearchAward, true, true },
        { "nsf", DevelopmentKind.ResearchAward, true, true },
        { "feed:fda-press-releases", DevelopmentKind.News, false, false },
        { "feed:nsf-news", DevelopmentKind.News, false, false },
        { "openfda", DevelopmentKind.Approval, true, false },
        { "openfda-devices", DevelopmentKind.Approval, true, true },
        { "biorxiv", DevelopmentKind.Preprint, false, false },
        { "medrxiv", DevelopmentKind.Preprint, false, false },
        // A filing links to its company by CIK only (Filings_LinkToEveryIssuerWithTheFilersCik...), never by a name.
        { "sec", DevelopmentKind.Filing, false, false },
        { "sec-6k", DevelopmentKind.Filing, false, false }
    };

    /// <summary>A test issuer whose aliases are every organization the page names, in whatever relation.</summary>
    private const string Everyone = "ZZORG";

    private static List<ClassifiedDraft> Kept(IReadOnlyList<DevelopmentDraft> drafts)
    {
        IClassifier classifier = new RuleClassifier();
        return drafts.Select(d => (Draft: d, Result: classifier.Classify(d)))
            .Where(c => !c.Result.Excluded)
            .Select(c => new ClassifiedDraft(c.Draft, c.Result.Classification))
            .ToList();
    }

    [PostgresTheory]
    [MemberData(nameof(Pages))]
    public async Task ARecordedPage_IsStoredWhole_AndRewritingItChangesNothing(string page)
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var drafts = await DraftsAsync(page);
        var kept = Kept(drafts);
        kept.Should().NotBeEmpty($"the recorded {page} page has records in scope");
        var ids = kept.Select(c => c.Draft.Id).Distinct().ToList();

        DevelopmentWriteResult first;
        await using (var db = world.Context())
            first = await world.Writer(db).UpsertAsync(kept);

        first.Should().BeEquivalentTo(new { Inserted = ids.Count, Updated = 0, Skipped = 0, Rejected = 0, FirstRejection = (string?)null });
        await using (var db = world.Context())
        {
            var stored = await db.Developments.AsNoTracking().Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.SourceKey }).ToListAsync();
            stored.Select(d => d.Id).Should().BeEquivalentTo(ids);
            stored.Select(d => d.SourceKey).Distinct().Should().Equal(kept[0].Draft.SourceKey);
            (await world.Writer(db).UpsertAsync(kept)).Should().BeEquivalentTo(new { Inserted = 0, Updated = 0, Unchanged = ids.Count, Rejected = 0 });
        }
    }

    [PostgresTheory]
    [MemberData(nameof(Expectations))]
    public async Task ARecordedPage_StoresItsKind_Facets_CompanyLinks_AndPlaces(string page, DevelopmentKind kind, bool linksCompanies,
        bool placed)
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var kept = Kept(await DraftsAsync(page)).Select(c => c with { Draft = DevelopmentRows.Normalize(c)!.Draft }).ToList();
        var organizations = kept.SelectMany(c => c.Draft.Subjects).Where(s => s.Kind == SubjectKind.Organization).Select(s => s.Label).Distinct().ToList();
        await using (var db = world.Context())
        {
            db.Issuers.Add(new Issuer(Everyone, "Test", "Every organization", "https://example.org/issuers", organizations));
            await db.SaveChangesAsync();
        }
        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync(kept)).Rejected.Should().Be(0);

        await using var read = world.Context();
        var ids = kept.Select(c => c.Draft.Id).ToList();
        var stored = await read.Developments.AsNoTracking().Include(d => d.Places).Include(d => d.Issuers).AsSplitQuery()
            .Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id);
        foreach (var (draft, classification) in kept)
        {
            var row = stored[draft.Id];
            var because = $"{draft.Id} on the {page} page";
            row.Kind.Should().Be(kind, because);
            row.FacetKeys.Should().Contain([Development.NetworkFacet, Development.KindFacet + kind], because);
            row.Domains.Should().BeEquivalentTo(classification.Domains.Distinct(), because);
            row.FacetKeys.Where(k => k.StartsWith(Development.DomainFacet, StringComparison.Ordinal))
                .Should().BeEquivalentTo(classification.Domains.Distinct().Select(d => Development.DomainFacet + d), because);
            row.StructureIds.Should().BeEquivalentTo(classification.Associations.Select(a => a.StructureId).Distinct(), because);

            var issuerOrganization = draft.Subjects.FirstOrDefault(s =>
                s.Kind == SubjectKind.Organization && DevelopmentRows.IssuerRelations.Contains(s.Relation));
            if (issuerOrganization is null)
            {
                row.Companies.Should().BeEmpty(because + " names no organization in an issuer relation");
                row.FacetKeys.Should().NotContain(Development.MarketsFacet, because);
            }
            else
            {
                row.Companies.Should().Equal([Everyone], because);
                row.FacetKeys.Should().Contain([Development.MarketsFacet, Development.CompanyFacet + Everyone], because);
                row.Issuers.Should().ContainSingle().Which.Should().BeEquivalentTo(new
                {
                    Symbol = Everyone, Role = issuerOrganization.Relation, Basis = IssuerBasis.Alias, SourceUrl = draft.Url,
                    Locator = $"{issuerOrganization.Relation}: {issuerOrganization.Label}"
                }, because);
            }

            row.Places.Select(p => p.Label).Should().BeEquivalentTo(draft.Places.Select(p => p.Label), because);
            row.PlaceCount.Should().Be(draft.Places.Count, because);
            if (draft.Places.Count > 0)
                row.FacetKeys.Should().Contain(Development.GlobeFacet, because);
            else
                row.FacetKeys.Should().NotContain(Development.GlobeFacet, because);
        }

        stored.Values.Any(d => d.Companies.Length > 0).Should().Be(linksCompanies,
            linksCompanies ? $"the {page} page's records name their companies" : $"nothing on the {page} page names a company");
        stored.Values.Any(d => d.PlaceCount > 0).Should().Be(placed, $"the {page} page {(placed ? "places" : "doesn't place")} its records");
    }

    [PostgresFact]
    public async Task AnApprovalStoredUnderItsCapitalTitle_TakesTheNewTitle_WithoutATrackedChange()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var kept = Kept(await DraftsAsync("openfda"));
        kept.Select(c => c.Draft.Title).Should().Contain("Eydenzelt (aflibercept-boav), BLA 761377");
        var asBefore = kept.Select(c => c with { Draft = c.Draft with { Title = c.Draft.Title.ToUpperInvariant() } })
            .ToList();
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync(asBefore);

        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync(kept)).Should().BeEquivalentTo(new { Inserted = 0, Updated = kept.Count, Changes = 0 },
                "a new title is new content, but not a change anyone follows");
        await using var read = world.Context();
        (await read.DevelopmentChanges.CountAsync()).Should().Be(0);
        (await read.Developments.AsNoTracking().Select(d => d.Title).ToListAsync()).Should().BeEquivalentTo(kept.Select(c => c.Draft.Title));
    }

    private sealed class Filers(params Filer[] filers) : IFilerDirectory
    {
        public Task<IReadOnlyList<Filer>> ListAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Filer>>(filers);
    }

    private const string AbbVieCik = "0001551152";

    [PostgresFact]
    public async Task Filings_LinkToEveryIssuerWithTheFilersCik_NeverByName_AndFollowTheIssuerList()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var kept = Kept(await DraftsAsync("sec"));
        var ids = kept.Select(c => c.Draft.Id).ToList();
        ids.Should().HaveCountGreaterThan(1);
        Issuer AbbVie(string symbol, string? cik) =>
            new(symbol, "NYSE", "AbbVie Inc.", $"https://www.sec.gov/cgi-bin/browse-edgar?action=getcompany&CIK={AbbVieCik}", ["AbbVie Inc."], cik);
        await using (var db = world.Context())
        {
            // ABBVX: the same company under a second symbol; ABBVN: the name alone, which never links a filing.
            db.Issuers.AddRange(AbbVie("ABBV", AbbVieCik), AbbVie("ABBVX", AbbVieCik), AbbVie("ABBVN", null));
            await db.SaveChangesAsync();
        }

        async Task<IReadOnlyList<Development>> StoredAsync()
        {
            await using var read = world.Context();
            return await read.Developments.AsNoTracking().Include(d => d.Issuers).Where(d => ids.Contains(d.Id)).ToListAsync();
        }

        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync(kept)).Should().BeEquivalentTo(new { Inserted = ids.Count, Rejected = 0 });
        foreach (var row in await StoredAsync())
        {
            row.Companies.Should().BeEquivalentTo(["ABBV", "ABBVX"], row.Id);
            row.FacetKeys.Should().Contain([Development.MarketsFacet, Development.CompanyFacet + "ABBV", Development.CompanyFacet + "ABBVX"], row.Id);
            row.Issuers.Should().HaveCount(2).And.OnlyContain(i => i.Basis == IssuerBasis.Cik && i.Role == DevelopmentWriter.FilerRole
                && i.Locator == $"Filer: CIK {AbbVieCik}" && i.SourceUrl == row.Url, row.Id);
        }

        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync(kept)).Should().BeEquivalentTo(new { Inserted = 0, Updated = 0, Unchanged = ids.Count });

        await using (var db = world.Context())
        {
            (await db.Issuers.SingleAsync(i => i.Symbol == "ABBVX")).SetCik(null);
            db.Issuers.Add(AbbVie("ABBVZ", AbbVieCik));
            await db.SaveChangesAsync();
        }
        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync(kept)).Should().BeEquivalentTo(new { Inserted = 0, Updated = ids.Count, Changes = 0 },
                "the next run relinks the filings it re-reads to the issuers that have the CIK now");
        foreach (var row in await StoredAsync())
        {
            row.Companies.Should().BeEquivalentTo(["ABBV", "ABBVZ"], row.Id);
            row.FacetKeys.Should().NotContain(Development.CompanyFacet + "ABBVX", row.Id);
        }
    }
}
