using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Domain;
using Biostox.Domain.Intelligence;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Explore;
using Jagveer.Platform.Contracts.Problems;

public sealed class ExploreModelTests
{
    [Theory]
    [InlineData("  ModernaTX,  Inc. ", "modernatx, inc")]
    [InlineData("AstraZeneca", "astrazeneca")]
    [InlineData("ASTRAZENECA", "astrazeneca")]
    [InlineData("Pfizer\tInc.,", "pfizer inc")]
    [InlineData("Ｆｕｌｌｗｉｄｔｈ  Ｂｉｏ", "fullwidth bio")]
    [InlineData("ﬁbroblast", "fibroblast")]
    [InlineData("Dana-Farber Cancer Institute...", "dana-farber cancer institute")]
    public void SubjectKey_Normalize_FoldsCaseWidthWhitespaceAndTrailingPunctuation(string label, string expected) =>
        SubjectKey.Normalize(label).Should().Be(expected);

    [Fact]
    public void SubjectKey_Id_IsKindAndTheFirst16HexOfTheNormalizedLabelsHash()
    {
        // sha256("astrazeneca") starts with this; the bundled ids hashed the raw label instead and are recomputed.
        var expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData("astrazeneca"u8.ToArray()))[..16].ToLowerInvariant();
        SubjectKey.Id(SubjectKind.Organization, "AstraZeneca").Should().Be("organization-" + expected);
        SubjectKey.Id(SubjectKind.Organization, " ASTRAZENECA. ").Should().Be(SubjectKey.Id(SubjectKind.Organization, "AstraZeneca"));
        SubjectKey.Id(SubjectKind.Intervention, "AstraZeneca").Should().StartWith("intervention-");
    }

    [Theory]
    [InlineData("Organization", SubjectKind.Organization)]
    [InlineData("Site", SubjectKind.Organization)]
    [InlineData("Drug", SubjectKind.Intervention)]
    [InlineData("Cell therapy", SubjectKind.Intervention)]
    [InlineData("Gene therapy", SubjectKind.Intervention)]
    [InlineData("Molecule", SubjectKind.Intervention)]
    [InlineData("Protein", SubjectKind.Intervention)]
    [InlineData("Condition", SubjectKind.Condition)]
    [InlineData("Product", SubjectKind.Product)]
    [InlineData("Technology", SubjectKind.Technology)]
    [InlineData("Instrument", SubjectKind.Other)]
    public void SubjectKey_KindOf_MapsTheCollectionsKindsOntoSix(string kind, SubjectKind expected) =>
        SubjectKey.KindOf(kind).Should().Be(expected);

    [Theory]
    [InlineData(37.86571, -122.29874, 4, "37.8657,-122.2987")]
    [InlineData(37.86571, -122.29874, 1, "37.9,-122.3")]
    [InlineData(-0.00001, 0.00004, 4, "0.0000,0.0000")]
    [InlineData(42.36005, -71.05895, 4, "42.3601,-71.0590")]
    public void PlaceKeys_RoundHalfAwayFromZero_WithoutNegativeZero(double lat, double lon, int decimals, string expected) =>
        DevelopmentPlace.KeyFor(lat, lon, decimals).Should().Be(expected);

    [Fact]
    public void DevelopmentIds_FollowTheCollection()
    {
        DevelopmentIds.ClinicalTrial("NCT07911553").Should().Be("ctg-nct07911553");
        DevelopmentIds.NihAward("11327243").Should().Be("nih-11327243");
        DevelopmentIds.NsfAward("2208133").Should().Be("nsf-2208133");
        DevelopmentIds.News("https://www.fda.gov/news/one").Should().MatchRegex("^news-[0-9a-f]{16}$");
    }

    [Fact]
    public void Development_KeepsItsFacetKeysInStepWithItsRows()
    {
        var development = Development.Create(new DevelopmentContent("ctg-nct1", DevelopmentKind.ClinicalStudy, "Title", "Summary",
            "https://example.org", "ClinicalTrials.gov", "ctgov", "NCT1", new DateOnly(2026, 1, 1), "{}", "e", "k", "l", "lic", "hash"),
            DateTimeOffset.UnixEpoch);
        development.FacetKeys.Should().Equal("network", "k:ClinicalStudy");

        development.ReplaceStructures(AssociationBasis.Rule, [Structure("heart", AssociationBasis.Rule)], ExploreTaxonomy.LensOf);
        development.ReplaceStructures(AssociationBasis.Curated, [Structure("cell-energy", AssociationBasis.Curated)], ExploreTaxonomy.LensOf);
        development.ReplacePlaces([new DevelopmentPlace("Boston", 42.36005, -71.05895, "Study site", "c", "l", "exact"),
            new DevelopmentPlace("Cambridge", 42.37, -71.11, "Study site", "c", "l", "exact")]);
        development.ReplaceIssuers(IssuerBasis.Curated, [new DevelopmentIssuer("MRNA", "Lead sponsor", "https://example.org", "l", IssuerBasis.Curated)]);
        development.ReplaceIssuers(IssuerBasis.Alias, [new DevelopmentIssuer("MRNA", "Collaborator", "https://example.org", "l", IssuerBasis.Alias),
            new DevelopmentIssuer("AZN", "Collaborator", "https://example.org", "l", IssuerBasis.Alias)]);
        development.Classify(["biopharma", "tools", "biopharma"], 1, ["Phase3", "Company"]);

        development.StructureIds.Should().Equal("cell-energy", "heart");
        development.Companies.Should().Equal("AZN", "MRNA");
        development.Issuers.Single(i => i.Symbol == "MRNA").Basis.Should().Be(IssuerBasis.Curated, "a reviewed link wins over an alias match");
        development.CellKeys.Should().Equal("42.4,-71.1");
        development.PlaceCount.Should().Be(2);
        development.FacetKeys.Should().BeEquivalentTo("network", "globe", "markets", "l:body", "l:cell", "s:heart", "s:cell-energy",
            "c:AZN", "c:MRNA", "d:biopharma", "d:tools", "k:ClinicalStudy", "y:Phase3", "y:Company");

        // Replacing one basis keeps the other; replacing places by ordinal updates rows in place.
        development.ReplaceStructures(AssociationBasis.Rule, [], ExploreTaxonomy.LensOf);
        development.ReplacePlaces([new DevelopmentPlace("Seattle", 47.6, -122.3, "Study site", "c", "l", "exact")]);
        development.ReplaceIssuers(IssuerBasis.Alias, []);
        development.StructureIds.Should().Equal("cell-energy");
        development.Places.Should().ContainSingle().Which.Ordinal.Should().Be(0);
        development.FacetKeys.Should().BeEquivalentTo("network", "globe", "markets", "l:cell", "s:cell-energy", "c:MRNA",
            "d:biopharma", "d:tools", "k:ClinicalStudy", "y:Phase3", "y:Company");

        FluentActions.Invoking(() => new DevelopmentPlace("Nowhere", 91, 0, "r", "c", "l", "exact")).Should().Throw<RuleException>();
        FluentActions.Invoking(() => development.Update(new DevelopmentContent("other", DevelopmentKind.News, "t", "s", "u", "p", "ctgov", "n",
            default, "{}", "e", "k", "l", "lic", "h"), DateTimeOffset.UnixEpoch)).Should().Throw<RuleException>();
    }

    [Theory]
    [InlineData("A short summary.", "A short summary.")]
    public void CardSummary_KeepsShortText(string summary, string expected) =>
        Biostox.Infrastructure.Intelligence.ExploreReader.CardSummary(summary).Should().Be(expected);

    [Fact]
    public void CardSummary_CutsLongTextAtAWordWithinTheLimit()
    {
        var summary = string.Join(' ', Enumerable.Repeat("biotechnology", 40));
        var card = Biostox.Infrastructure.Intelligence.ExploreReader.CardSummary(summary);
        card.Length.Should().BeLessThanOrEqualTo(280);
        card.Should().EndWith("biotechnology…");
    }

    [Fact]
    public void Cursors_RoundTrip_AndRejectGarbage()
    {
        var cursor = new ExploreCursor(new DateOnly(2026, 11, 2), "ctg-nct07911553", 1834, 50);
        ExploreCursor.Parse(cursor.Encode()).Should().Be(cursor);
        OffsetCursor.Parse(OffsetCursor.Encode(150)).Should().Be(150);
        OffsetCursor.Parse(null).Should().Be(0);
        foreach (var garbage in new[] { "", "not base64!", OffsetCursor.Encode(150), Convert.ToBase64String("[\"explore\",\"nope\",\"x\",\"1\",\"0\"]"u8.ToArray()),
                     new ExploreCursor(cursor.Date, "Not an id", 1, 0).Encode(), new ExploreCursor(cursor.Date, "x", -1, 0).Encode() })
            FluentActions.Invoking(() => ExploreCursor.Parse(garbage)).Should().Throw<ExploreFilterException>().Which.Filter.Should().Be("cursor");
        FluentActions.Invoking(() => OffsetCursor.Parse("x")).Should().Throw<ExploreFilterException>();
    }

    [Theory]
    [InlineData(DevelopmentKind.ClinicalStudy, "registration")]
    [InlineData(DevelopmentKind.ResearchAward, "funding record")]
    [InlineData(DevelopmentKind.News, "news item")]
    [InlineData(DevelopmentKind.Announcement, "announcement")]
    public void Qualifiers_NameWhatEachKindDoesntEstablish(DevelopmentKind kind, string mentions) =>
        RecordQualifiers.For(kind).Should().Contain(mentions);

    private static DevelopmentStructure Structure(string id, string basis) => new(id, basis, "Research topic", "c", "e", "l", id);
}
