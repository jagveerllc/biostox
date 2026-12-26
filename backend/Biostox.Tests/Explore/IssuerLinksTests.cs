using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Biostox.Tests.Ingestion;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>
/// The seed import links stored records to issuers they name but aren't linked to: records stored before an issuer,
/// one of its aliases, or their organization's relation (an approval's sponsor or applicant) counted.
/// </summary>
public sealed class IssuerLinksTests
{
    [PostgresFact]
    public async Task StoredApprovals_AreLinkedToTheirSponsorsCompany_OnceAndOnlyOnce()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var drafts = (await new OpenFdaAdapter(Recorded.Client(_ => Recorded.Ok(Recorded.Read("openfda-drugs.json"))).Client, Recorded.Options(),
                new TestClock(Recorded.RecordedAt), Recorded.Gazetteer)
            .FetchAsync(new AwardWindow(new(2026, 11, 20), 30, OpenFdaAdapter.DrugsPart, 0).ToCursor(), default)).Drafts;
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync(drafts.Select(d => new ClassifiedDraft(d, new RuleClassifier().Classify(ClassificationInput.From(d)).Classification)).ToList());

        // Celltrion becomes an issuer after its approval is stored: the next import links the approval.
        await using (var db = world.Context())
        {
            db.Issuers.Add(new Issuer("CELTR", "Test", "Celltrion", "https://example.org/issuers", ["Celltrion Inc"]));
            await db.SaveChangesAsync();
        }
        await using (var db = world.Context())
            (await world.Importer(db).ImportAsync()).Linked.Should().Be(1);

        await using (var db = world.Context())
        {
            var approval = await db.Developments.AsNoTracking().Include(d => d.Issuers).SingleAsync(d => d.Id == "fda-bla761377-2");
            approval.Companies.Should().Equal("CELTR");
            approval.FacetKeys.Should().Contain([Development.MarketsFacet, Development.CompanyFacet + "CELTR"]);
            approval.SubjectText.Should().Contain("CELTR").And.Contain("Celltrion");
            approval.Issuers.Should().ContainSingle().Which.Should().BeEquivalentTo(new
            {
                Symbol = "CELTR", Role = "Sponsor", Basis = IssuerBasis.Alias, Locator = "Sponsor: CELLTRION INC", SourceUrl = approval.Url
            });
            (await db.Developments.CountAsync(d => d.Companies.Contains("CELTR"))).Should().Be(1, "the other approval's sponsor is another company");
            (await db.DevelopmentIssuers.CountAsync(i => i.Basis == IssuerBasis.Alias &&
                db.Developments.Any(d => d.Id == i.DevelopmentId && d.SourceKey == ExploreSources.Curated)))
                .Should().Be(0, "the bundled curated records keep only their reviewed links");
        }

        await using (var db = world.Context())
            (await world.Importer(db).ImportAsync()).Linked.Should().Be(0, "every start runs the import, and links are made once");

        // A new approval of the same sponsor is linked as it is written.
        var newer = drafts[0] with { Id = "fda-bla761377-9", NativeId = "BLA761377-ORIG-9" };
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync([new ClassifiedDraft(newer, DevelopmentClassification.None)]);
        await using (var db = world.Context())
            (await db.Developments.AsNoTracking().SingleAsync(d => d.Id == newer.Id)).Companies.Should().Equal("CELTR");
    }

    [PostgresFact]
    public async Task TheImport_StoresTheBundledIssuersSecKeys_AndFillsThemInForIssuersStoredWithout()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using (var db = world.Context())
        {
            var amgen = await db.Issuers.SingleAsync(i => i.Symbol == "AMGN");
            amgen.Cik.Should().Be("0000318154");
            (await db.Issuers.CountAsync(i => i.Cik == null)).Should().Be(0, "every bundled identity names its SEC key");
            // As stored before the bundle carried SEC keys.
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Issuers\" SET \"Cik\" = NULL WHERE \"Symbol\" = 'AMGN'");
        }
        await using (var db = world.Context())
            await world.Importer(db).ImportAsync();
        await using (var db = world.Context())
            (await db.Issuers.AsNoTracking().SingleAsync(i => i.Symbol == "AMGN")).Cik.Should().Be("0000318154");
    }

    [PostgresFact]
    public async Task TheImport_AddsTheDirectorysNewAliasesToStoredIssuers_ButLeavesConfiguredOnesAlone()
    {
        await using var world = await ExploreWorld.CreateAsync();
        // As an earlier release stored them: fewer aliases.
        await using (var db = world.Context())
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE \"Issuers\" SET \"Aliases\" = ARRAY['Amgen'] WHERE \"Symbol\" = 'AMGN'; " +
                "UPDATE \"Issuers\" SET \"Aliases\" = ARRAY['Pfizer'] WHERE \"Symbol\" = 'PFE'");

        var configured = new MarketsOptions
        {
            Issuers = [new MarketIssuerOptions { Symbol = "PFE", Exchange = "NYSE", Name = "Pfizer Inc.", IdentitySourceUrl = "https://example.org/pfe", Aliases = ["Pfizer"] }]
        };
        await using (var db = world.Context())
            (await world.Importer(db, configured).ImportAsync()).AliasesAdded.Should().BeGreaterThan(0);
        await using (var db = world.Context())
        {
            var amgen = await db.Issuers.AsNoTracking().SingleAsync(i => i.Symbol == "AMGN");
            amgen.Aliases.Should().Contain("Amgen");
            amgen.Aliases.Select(SubjectKey.Normalize).Should().Contain("amgen inc", "the directory spells the SEC name with and without its legal form");
            (await db.Issuers.AsNoTracking().SingleAsync(i => i.Symbol == "PFE")).Aliases.Should().Equal(["Pfizer"],
                "Markets:Issuers replaces the identity, so the import doesn't add to it");
        }
        await using (var db = world.Context())
            (await world.Importer(db, configured).ImportAsync()).AliasesAdded.Should().Be(0, "every start runs the import, and aliases are added once");
    }

    [PostgresFact]
    public async Task TheDirectory_LinksAnApprovalToAListedSponsorOutsideTheReviewedIssuers()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using (var db = world.Context())
        {
            var reviewed = new[] { "ABBV", "AMGN", "AZN", "BIIB", "BMY", "CRSP", "CTMX", "EDIT", "ENTA", "FDMT", "GILD", "GSK", "IVVD", "JNJ",
                "KRYS", "LLY", "MDGL", "MRK", "MRNA", "NVS", "ONC", "PFE", "PRME", "REGN", "SMMT", "SNY", "TNGX", "VRTX" };
            (await db.Issuers.CountAsync()).Should().BeGreaterThan(reviewed.Length);
            (await db.Issuers.Where(i => reviewed.Contains(i.Symbol)).CountAsync()).Should().Be(reviewed.Length);
            (await db.Issuers.CountAsync(i => i.Cik == null)).Should().Be(0, "every directory issuer has its SEC key");
        }

        // An openFDA approval whose sponsor is a listed company the directory knows by its SEC name.
        var drafts = (await new OpenFdaAdapter(Recorded.Client(_ => Recorded.Ok(Recorded.Read("openfda-drugs.json"))).Client, Recorded.Options(),
                new TestClock(Recorded.RecordedAt), Recorded.Gazetteer)
            .FetchAsync(new AwardWindow(new(2026, 11, 20), 30, OpenFdaAdapter.DrugsPart, 0).ToCursor(), default)).Drafts;
        var approval = drafts[0] with
        {
            Id = "fda-nda000001-1", NativeId = "NDA000001-ORIG-1",
            Subjects = [.. drafts[0].Subjects.Where(x => x.Kind != SubjectKind.Organization),
                new DraftSubject(SubjectKind.Organization, "VERTEX PHARMS INC", "Sponsor")]
        };
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync([new ClassifiedDraft(approval, DevelopmentClassification.None)]);
        await using (var db = world.Context())
            (await db.Developments.AsNoTracking().SingleAsync(d => d.Id == approval.Id)).Companies.Should().Equal("VRTX");
    }
}
