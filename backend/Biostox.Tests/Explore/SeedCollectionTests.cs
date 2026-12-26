using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Intelligence;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>The bundled collection's integrity checks, its mapping onto drafts, and the reviewed links it carries.</summary>
public sealed class SeedCollectionTests
{
    private static readonly byte[] Snapshot = Encoding.UTF8.GetBytes("A retained editorial source summary for deterministic tests.");
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Snapshot)).ToLowerInvariant();
    private static readonly Lazy<SeedCollection> Bundled = new(() => new SeedCollection());

    private static DiscoveryCollection Fixture() => new(1,
        new("test-collection", "review-1", "Test collection", "2026-11-01", "Deterministic test records only."),
        [Structure("brain"), Structure("cell-genome"), Structure("kidneys")],
        [Item("a", [Association("brain")]), Item("b", [Association("brain")]), Item("c", [Association("cell-genome")])]);

    private static DiscoveryStructure Structure(string id)
    {
        var s = ExploreTaxonomy.Structures.Single(x => x.Id == id);
        return new(s.Id, s.Lens, s.Label, s.ParentId, s.ReferenceFeatureId, s.Context, s.PresetIds);
    }

    private static DiscoveryAssociation Association(string id) =>
        new(id, "Research topic", "Explicit test context", "The source title explicitly names “Brain”. Test.", "title");

    private static DiscoveryItem Item(string id, DiscoveryAssociation[] associations) => new(id, "Announcement", "Title " + id, "2025-01-01",
        "Editorial summary " + id, ["biopharma"],
        new("https://example.org/" + id, "Title " + id, "Test publisher", "2025-01-01", "2026-11-01T00:00:00Z", Hash, "sources/test.txt", "Test fixture"),
        new("Test evidence " + id, "EditorialSummary", "summary:1"), associations,
        [new("subject-" + id, "Subject " + id, "Drug", "Named in announcement")], []);

    private static DiscoveryPolicy Policy(DiscoveryCollection collection) => new(1, collection.Dataset.Id, collection.Dataset.Revision,
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(collection, new JsonSerializerOptions(JsonSerializerDefaults.Web)))),
        "2026-11-01", "Synthetic test summaries only.",
        collection.Items.Select(i => new DiscoverySourcePolicy(i.Source.Url, i.Source.ContentHash, true, true, true, "Synthetic test fixture")).ToArray());

    [Fact]
    public void BundledCollection_PassesItsReviewPins_AndMatchesTheTaxonomyInCode()
    {
        var seed = Bundled.Value;
        seed.Items.Should().HaveCount(437);
        seed.Structures.Select(s => new ExploreStructure(s.Id, s.Lens, s.Label, s.ParentId, s.ReferenceFeatureId, s.Context, s.PresetIds.ToArray()))
            .Should().BeEquivalentTo(ExploreTaxonomy.Structures, o => o.WithStrictOrdering());
        ExploreTaxonomy.Structures.Should().HaveCount(39);
        ExploreTaxonomy.Lenses.Select(l => l.Id).Should().Equal(
            "markets", "globe", "network", "body", "cell", "ecosystem", "bioprocess", "industry", "consumer", "laboratory");
    }

    [Fact]
    public void TamperedSnapshotsOrCollectionBytes_StopTheImport()
    {
        var fixture = Fixture();
        FluentActions.Invoking(() => new SeedCollection(fixture, _ => Encoding.UTF8.GetBytes("tampered"), Policy(fixture)))
            .Should().Throw<InvalidOperationException>().WithMessage("*hash mismatch*");

        var bytes = JsonSerializer.SerializeToUtf8Bytes(fixture, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        FluentActions.Invoking(() => new SeedCollection([.. bytes, (byte)'\n'], _ => Snapshot, Policy(fixture)))
            .Should().Throw<InvalidOperationException>().WithMessage("*collection review hash mismatch*");

        var item = fixture.Items[0];
        foreach (var changed in new[]
                 {
                     item with { Associations = [Association("kidneys")] },
                     item with { Geography = [new("Invented point", 40, -70, "site", "invented context", "invented locator")] },
                     item with { Summary = "A different claim with the original approved source hash." }
                 })
            FluentActions.Invoking(() => new SeedCollection(fixture with { Items = [changed, .. fixture.Items.Skip(1)] }, _ => Snapshot, Policy(fixture)))
                .Should().Throw<InvalidOperationException>().WithMessage("*collection review hash mismatch*");
    }

    [Fact]
    public void InvalidProvenanceOrUnreviewedSources_StopTheImport()
    {
        var fixture = Fixture();
        var item = fixture.Items[0];
        foreach (var broken in new[]
                 {
                     item with { Source = item.Source with { ContentHash = "bad" } },
                     item with { Source = item.Source with { SnapshotPath = "../private.txt" } },
                     item with { Source = item.Source with { Url = "javascript:alert(1)" } },
                     item with { Evidence = item.Evidence with { Locator = "" } },
                     item with { Associations = [Association("unknown-structure")] },
                     item with { Kind = "UnverifiedStory" },
                     item with { Geography = [new("Invented", 91, 0, "site", "context", "locator")] }
                 })
        {
            var collection = fixture with { Items = [broken] };
            FluentActions.Invoking(() => new SeedCollection(collection, _ => Snapshot, Policy(fixture) with { CollectionHash = Policy(collection).CollectionHash }))
                .Should().Throw<InvalidOperationException>();
        }

        var policy = Policy(fixture);
        foreach (var denied in new[]
                 {
                     policy with { DatasetId = "another-collection" },
                     policy with { Sources = [] },
                     policy with { Sources = [policy.Sources[0] with { Retention = false }] },
                     policy with { Sources = [policy.Sources[0] with { CommercialUse = false }] }
                 })
            FluentActions.Invoking(() => new SeedCollection(fixture, _ => Snapshot, denied)).Should().Throw<InvalidOperationException>();

        var unregistered = fixture with { Items = [item with { Source = item.Source with { Url = "https://unreviewed.example.org/a" } }] };
        FluentActions.Invoking(() => new SeedCollection(unregistered, _ => Snapshot, policy with { CollectionHash = Policy(unregistered).CollectionHash }))
            .Should().Throw<InvalidOperationException>().WithMessage("*not registered*");
    }

    [Fact]
    public void AStructureOutsideTheTaxonomy_StopsTheImport()
    {
        var fixture = Fixture();
        var renamed = fixture with { Structures = [fixture.Structures[0] with { Lens = "cell" }, .. fixture.Structures.Skip(1)] };
        FluentActions.Invoking(() => new SeedCollection(renamed, _ => Snapshot, Policy(renamed)))
            .Should().Throw<InvalidOperationException>().WithMessage("*taxonomy*");
    }

    [Fact]
    public void Records_MapOntoDrafts_WithSourceKeysIdsFactsAndBases()
    {
        var developments = SeedRecords.Developments(Bundled.Value).ToDictionary(d => d.Draft.Id);
        developments.Values.GroupBy(d => d.Draft.SourceKey).ToDictionary(g => g.Key, g => g.Count())
            .Should().BeEquivalentTo(new Dictionary<string, int> { ["ctgov"] = 140, ["nih"] = 130, ["nsf"] = 143, ["curated"] = 24 });

        var study = developments["ctg-nct07911553"];
        study.Draft.Kind.Should().Be(DevelopmentKind.ClinicalStudy);
        study.Draft.NativeId.Should().Be("NCT07911553");
        study.Draft.EventDate.Should().Be(new DateOnly(2026, 11, 2));
        study.Draft.Facts["status"]!.GetValue<string>().Should().Be("NOT_YET_RECRUITING");
        study.Draft.Facts["phases"]!.AsArray().Select(p => p!.GetValue<string>()).Should().Equal("PHASE3");
        study.Draft.Facts["interventions"]!.AsArray().Should().Contain(i => i!.GetValue<string>() == "Rituximab");
        study.Draft.Subjects.Should().Contain(new DraftSubject(SubjectKind.Organization, "AstraZeneca", "Lead sponsor"));
        study.Issuers.Should().ContainSingle(i => i.Symbol == "AZN" && i.Role == "Lead sponsor");
        study.FirstSeenAt.Should().Be(DateTimeOffset.Parse("2026-11-03T07:29:38.692451+00:00"));

        var award = developments["nih-11327243"];
        award.Draft.NativeId.Should().Be("11327243");
        award.Draft.Facts["activityCode"]!.GetValue<string>().Should().Be("R01");
        award.Draft.Facts["awardDate"]!.GetValue<string>().Should().Be("2026-04-21");
        award.Draft.Places.Should().OnlyContain(p => p.Precision == "city");

        var nsf = developments["nsf-2208133"];
        nsf.Draft.Facts["awardId"]!.GetValue<string>().Should().Be("2208133");
        nsf.RuleAssociations.Should().ContainSingle(a => a.StructureId == "soil").Which.MatchedText.Should().Be("soils");
        nsf.CuratedAssociations.Select(a => a.StructureId).Should().BeEquivalentTo("agriculture", "climate");

        var announcement = developments["evonik-rhamnolipid-production-2024"];
        announcement.Draft.SourceKey.Should().Be("curated");
        announcement.Draft.Facts.Should().BeEmpty();
        announcement.RuleAssociations.Should().BeEmpty();
        announcement.CuratedAssociations.Select(a => a.StructureId).Should().Contain(["consumer-care", "industry-chemicals", "cultivation", "products"]);

        developments.Values.Where(d => d.Draft.SourceKey == "ctgov").SelectMany(d => d.Draft.Places).Should().OnlyContain(p => p.Precision == "exact");
    }

    [Fact]
    public void TheIssuerDirectory_HasTheReviewedIssuers_TheirSecKeys_AndAliasesThatNameOneCompanyEach()
    {
        var issuers = SeedRecords.Issuers();
        issuers.Should().HaveCountGreaterThan(28).And.OnlyContain(i => i.Aliases.Count > 0 && Issuer.IsCik(i.Cik));
        issuers.Select(i => i.Symbol).Should().OnlyHaveUniqueItems();
        issuers.Should().Contain(i => i.Symbol == "ABBV" && i.Name == "AbbVie Inc." && i.Aliases.Contains("AbbVie") && i.Cik == "0001551152");
        issuers.Should().OnlyContain(i => i.Symbol.Length <= Issuer.MaxSymbolLength && i.Name.Length <= Issuer.MaxNameLength
            && i.IdentitySourceUrl.StartsWith("https://") && i.Aliases.All(a => a.Length <= Subject.MaxLabelLength));

        // The builder drops an alias two companies share, and never keeps an excluded name.
        var owners = issuers.SelectMany(i => i.Aliases.Select(SubjectKey.Normalize).Distinct().Select(alias => (alias, i.Symbol)))
            .GroupBy(x => x.alias).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        owners.Should().BeEmpty();
        issuers.SelectMany(i => i.Aliases).Select(SubjectKey.Normalize).Should().NotContain(["merck", "genentech, inc", "hoffmann-la roche"]);
    }

    [Theory]
    [InlineData("nsf-2627941", "industry-textiles", "maize silk is not a textile application")]
    [InlineData("nsf-2112169", "industry-textiles", "fiber-assisted cultured meat is not textile production")]
    [InlineData("nsf-2533124", "consumer-living", "a generic biomaterials award does not establish home furnishing use")]
    [InlineData("nsf-2553466", "lab-automation", "robot learning for aquatic capture is not laboratory automation")]
    [InlineData("nsf-2629408", "lab-sequencing", "sequence determinants in protein misfolding are not a sequencing technology")]
    [InlineData("ctg-nct07580001", "lab-benches", "a clinical assay trial is not automatically bench-tool development")]
    [InlineData("ctg-nct07910474", "lab-microscopy", "clinical PET/MRI is not microscopy")]
    [InlineData("nih-11327243", "lab-microscopy", "brain metabolism MRI is not microscopy")]
    [InlineData("nsf-2523979", "climate", "carbon metabolism does not establish a climate application")]
    [InlineData("nsf-2533124", "climate", "methane feedstock alone does not establish climate mitigation")]
    [InlineData("nsf-2105482", "agriculture", "wild shrub-grass interactions are not automatically farming research")]
    [InlineData("nih-11237045", "agriculture", "Rice is an institution name in this award, not a crop application")]
    public void ReviewedExclusions_StayExcluded(string id, string structure, string because) =>
        Bundled.Value.Items.Single(i => i.Id == id).Associations.Should().NotContain(a => a.StructureId == structure, because);

    [Theory]
    [InlineData("illumina-miseq-i100-2024", "lab-sequencing")]
    [InlineData("beckman-biomek-i3-2025", "lab-benches")]
    [InlineData("zeiss-axioscan-spatial-2025", "lab-automation")]
    [InlineData("nsf-2630750", "agriculture")]
    [InlineData("nsf-2520742", "climate")]
    [InlineData("nsf-2702004", "climate")]
    public void ReviewedApplicationLinks_ArePresent(string id, string structure) =>
        Bundled.Value.Items.Single(i => i.Id == id).Associations.Should().Contain(a => a.StructureId == structure && a.Locator.Length > 0);

    [Fact]
    public void EveryApplicationTarget_HasReviewedRecords()
    {
        foreach (var structure in ExploreTaxonomy.Structures.Where(s => s.Lens is "industry" or "consumer" or "laboratory"))
            Bundled.Value.Items.Should().Contain(i => i.Associations.Any(a => a.StructureId == structure.Id), structure.Id);
    }
}
