using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Tests.Explore;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace Biostox.Tests.Ingestion;

public class ClassifierTests(ITestOutputHelper output)
{
    private static readonly RuleClassifier Classifier = new();

    private static ClassificationInput Study(string title, string[]? conditions = null, string[]? keywords = null,
        string[]? interventions = null, string[]? types = null) =>
        new(ExploreSources.ClinicalTrials, DevelopmentKind.ClinicalStudy, "NCT00000001", title, conditions ?? [], keywords ?? [],
            interventions ?? [], types ?? ["DRUG"]);

    private static ClassificationInput Award(string source, string title, string nativeId = "1") =>
        new(source, DevelopmentKind.ResearchAward, nativeId, title, [], [], [], []);

    [Fact]
    public void TheRuleSetMatchesTheTaxonomy()
    {
        Classifier.Revision.Should().Be(ExploreTaxonomy.ClassificationRevision);
        DevelopmentRules.StructureRules.Select(r => r.StructureId).Should().OnlyHaveUniqueItems()
            .And.BeEquivalentTo(ExploreTaxonomy.Structures.Select(s => s.Id), "every structure has a rule");
        DevelopmentRules.StructureRules.Select(r => r.Domain).OfType<string>().Should().OnlyContain(d => ExploreTaxonomy.IsDomain(d));
        DevelopmentRules.DomainRules.Select(r => r.Domain).Should().BeEquivalentTo(ExploreTaxonomy.Domains.Select(d => d.Id));
    }

    [Fact]
    public void TitleLinks_KeepTheMatchedText_AndTheCollectionsWording()
    {
        var result = Classifier.Classify(Award(ExploreSources.Nih, "Genome Editing Shared Resource"));

        result.Excluded.Should().BeFalse();
        result.Classification.Domains.Should().BeEquivalentTo("synbio", "tools");
        var link = result.Classification.Associations.Should().ContainSingle().Subject;
        link.Should().BeEquivalentTo(new DraftAssociation("cell-genome", "Research topic",
            "Topic named in the source title; species, mechanism and subcellular localization are not inferred. Funded research scope, not a completed result.",
            "The source title explicitly names “Genome”. This connection is a research-topic index, not proof of a biological mechanism or measured location.",
            "RePORTER Project API: project_title", "Genome"));
    }

    [Fact]
    public void Studies_LinkFromConditionsKeywordsAndInterventions_TitleFirst()
    {
        var result = Classifier.Classify(Study("A Study of XYZ-101 in Adults", conditions: ["Heart Failure", "Kidney Disease"],
            keywords: ["mRNA vaccine"], interventions: ["Placebo"], types: ["BIOLOGICAL", "DIAGNOSTIC_TEST"]));

        result.Classification.Domains.Should().BeEquivalentTo("biopharma", "diagnostics");
        result.Classification.Associations.Select(a => (a.StructureId, a.MatchedText, a.Locator)).Should().BeEquivalentTo(
        [
            ("heart", "Heart", "protocolSection.conditionsModule.conditions[0]"),
            ("kidneys", "Kidney", "protocolSection.conditionsModule.conditions[1]"),
            ("cell-rna", "mRNA", "protocolSection.conditionsModule.keywords[0]")
        ]);
        result.Classification.Associations.Should().OnlyContain(a => a.Role == "Study topic" && a.Context.Contains("Clinical registry context"));
        result.Classification.Associations.First().Explanation.Should().Be(
            "The registered condition “Heart Failure” names “Heart”. This connection is a research-topic index, not proof of a biological mechanism or measured location.");

        var titled = Classifier.Classify(Study("CRISPR Editing for Heart Failure and Food Allergy", conditions: ["Heart Failure"]));
        titled.Classification.Domains.Should().BeEquivalentTo("biopharma", "food", "synbio");
        titled.Classification.Associations.Single(a => a.StructureId == "heart").Locator.Should().Be("protocolSection.identificationModule.briefTitle");
    }

    [Theory]
    [InlineData("Geographic Atrophy Secondary to Age-related Macular Degeneration", "eyes")]
    [InlineData("HER2-positive Breast Cancer", "breast")]
    [InlineData("Moderately to Severely Active Crohn's Disease", "bowel")]
    [InlineData("Muscle Invasive Urothelial Carcinoma", "bladder")]
    [InlineData("Platinum-resistant Ovarian Cancer", "uterus")]
    [InlineData("Persistent Cervical Cancer", "uterus")]
    [InlineData("Metastatic Prostatic Neoplasm", "prostate")]
    [InlineData("Severe Haemophilia A", "blood")]
    [InlineData("Failed Bone Marrow Transplant", "blood")]
    [InlineData("Rheumatoid Arthritis of the Knee", "bones")]
    [InlineData("Gallbladder Surgery With High Blood Pressure and Neck (Cervical) Pain in a Joint Project")]
    public void Studies_ArePlacedOnTheRegionTheirConditionNames(string condition, params string[] regions)
    {
        Classifier.Classify(Study("A Study of XYZ-101 in Adults", conditions: [condition])).Classification.Associations
            .Select(a => a.StructureId).Should().Equal(regions);
    }

    [Fact]
    public void ProkaryoteGenomes_AreNotPlacedInTheNucleus()
    {
        Classifier.Classify(Award(ExploreSources.Nsf, "Genome evolution of soil bacteria")).Classification.Associations
            .Select(a => a.StructureId).Should().BeEquivalentTo("soil");
    }

    [Theory]
    [InlineData("2511843", "Microscopy of novel materials", "reviewed-out-of-scope")]
    [InlineData("1", "Workshop on synthetic biology", "education-or-out-of-scope")]
    [InlineData("1", "Quantum algorithms for logistics", "no-title-supported-biotech-topic")]
    [InlineData("1", "Groundwater flow in fractured granite", "nonbiological-environment")]
    public void NsfAwards_FollowTheCollectionsExclusions(string nativeId, string title, string reason)
    {
        Classifier.Classify(Award(ExploreSources.Nsf, title, nativeId)).Exclusion.Should().Be(reason);
    }

    [Fact]
    public void NsfPlantTitles_AreNotBiopharma_AndApplicationLinksImplyTheirDomain()
    {
        Classifier.Classify(Award(ExploreSources.Nsf, "Plant disease resistance in wheat")).Classification.Domains
            .Should().BeEquivalentTo("agriculture");
        Classifier.Classify(Award(ExploreSources.Nsf, "Biobased chemicals from lignin")).Classification.Domains
            .Should().BeEquivalentTo("industrial");
        Classifier.Classify(Award(ExploreSources.Nsf, "Groundwater microbial communities")).Excluded.Should().BeFalse();
    }

    [Fact]
    public void NihAwards_WithoutADomain_AreTools_AndReviewedExclusionsApply()
    {
        Classifier.Classify(Award(ExploreSources.Nih, "Statistical methods core")).Classification.Domains.Should().Equal("tools");
        Classifier.Classify(Award(ExploreSources.Nih, "Mentoring program", "11395366")).Exclusion.Should().Be("reviewed-out-of-scope");
    }

    [Fact]
    public void Headlines_TakeTheirTitleDomains_AndAreNeverExcluded()
    {
        var result = Classifier.Classify(Award("feed:fda-press-releases", "FDA approves first gene therapy for a rare liver disease")
            with { Kind = DevelopmentKind.News });

        result.Excluded.Should().BeFalse();
        result.Classification.Domains.Should().Equal("biopharma");
        var link = result.Classification.Associations.Should().ContainSingle().Subject;
        link.Should().BeEquivalentTo(new { StructureId = "liver", Role = "Headline topic", Locator = "feed.item.title", MatchedText = "liver" });
        Classifier.Classify(Award("feed:nsf-news", "Podcast: a conversation about the sea") with { Kind = DevelopmentKind.News })
            .Should().BeEquivalentTo(new { Excluded = false, Classification = new { Domains = Array.Empty<string>() } });
    }

    [Fact]
    public void Approvals_AreBiopharmaOrDiagnostics_AndLinkFromTheirTitle()
    {
        var drug = Classifier.Classify(new ClassificationInput(ExploreSources.OpenFdaKey, DevelopmentKind.Approval, "BLA761377-ORIG-2",
            "LUNGVAX (lung cancer vaccine), BLA 761377", [], [], [], []));
        var device = Classifier.Classify(new ClassificationInput(ExploreSources.OpenFdaKey, DevelopmentKind.Approval, "P220016",
            "HepQuant SHUNT Liver Diagnostic Test (Test for Esophageal Varices), PMA P220016", [], [], [], []));

        drug.Classification.Domains.Should().BeEquivalentTo("biopharma");
        drug.Classification.Associations.Single().Should().BeEquivalentTo(new
        {
            StructureId = "lungs", Role = RuleClassifier.ApprovalRole, MatchedText = "lung",
            Locator = "openFDA: brand or trade name and active ingredients or generic name"
        });
        drug.Classification.Associations.Single().Context.Should().EndWith("Regulatory record; the approved labeling, not this link, says what the product is for.");
        device.Classification.Domains.Should().BeEquivalentTo("diagnostics", "biopharma");
        device.Classification.Associations.Select(a => a.StructureId).Should().Equal("liver");
    }

    [Fact]
    public void Preprints_TakeTitleAndCategoryDomains_AndAreLeftOutWithNone()
    {
        static ClassificationInput Preprint(string title, string? category) =>
            new(ExploreSources.BioRxivKey, DevelopmentKind.Preprint, "10.1101/2026.12.01.1", title, [], [], [], [], category);

        var hinted = Classifier.Classify(Preprint("Chimera resolves closely related species in metagenomes", "Bioinformatics"));
        var titled = Classifier.Classify(Preprint("A CRISPR screen in yeast", "molecular biology"));
        var none = Classifier.Classify(Preprint("Courtship song variation across populations", "molecular biology"));

        hinted.Classification.Domains.Should().BeEquivalentTo("tools");
        titled.Classification.Domains.Should().BeEquivalentTo("synbio", "tools");
        titled.Classification.Associations.Single().Should().BeEquivalentTo(new { StructureId = "cell-genome", Role = RuleClassifier.PreprintRole });
        titled.Classification.Associations.Single().Context.Should().EndWith("Preprint, not peer reviewed.");
        none.Exclusion.Should().Be("no-title-supported-biotech-topic");
        DevelopmentRules.PreprintCategories.Values.Should().OnlyContain(d => ExploreTaxonomy.IsDomain(d));

        var facts = new JsonObject { [DevelopmentFacts.Category] = "cancer biology" };
        ClassificationInput.From(ExploreSources.BioRxivKey, DevelopmentKind.Preprint, "10.1101/x", "Title", facts).Category.Should().Be("cancer biology");
    }

    [Fact]
    public void InputFromStoredFacts_ReadsConditionsKeywordsInterventionsAndTypes()
    {
        var facts = new JsonObject
        {
            [DevelopmentFacts.Conditions] = new JsonArray("Lung Cancer"),
            [IngestionFacts.Keywords] = new JsonArray("CRISPR"),
            [DevelopmentFacts.Interventions] = new JsonArray("Drug A", 7),
            [IngestionFacts.InterventionTypes] = new JsonArray("DRUG")
        };
        var input = ClassificationInput.From("ctgov", DevelopmentKind.ClinicalStudy, "NCT1", "Title", facts);
        input.Conditions.Should().Equal("Lung Cancer");
        input.Keywords.Should().Equal("CRISPR");
        input.Interventions.Should().Equal("Drug A");
        input.InterventionTypes.Should().Equal("DRUG");
        ClassificationInput.From("ctgov", DevelopmentKind.ClinicalStudy, "NCT1", "Title", null).Conditions.Should().BeEmpty();
    }

    /// <summary>
    /// Replays the bundled ClinicalTrials.gov, NIH and NSF records through the rules and compares them with the links
    /// and domains the collection's builder stored. Every stored title link must come back; extra
    /// links come from the merged headline terms and, for studies, conditions, keywords and interventions.
    /// </summary>
    [Fact]
    public void AgreesWithTheBundledCollection()
    {
        var seed = ExploreWorld.Seed.Value;
        var rows = seed.Items.Where(i => SeedRecords.SourceKeyOf(i.Id) != ExploreSources.Curated).Select(item =>
        {
            var record = SeedRecords.Development(item, seed.SnapshotFacts(item));
            var input = ClassificationInput.From(record.Draft);
            if (record.Draft.SourceKey == ExploreSources.ClinicalTrials && seed.SnapshotFacts(item)?["interventions"] is JsonArray interventions)
                input = input with { InterventionTypes = interventions.Select(i => (string?)i?["type"]).OfType<string>().ToList() };
            var result = Classifier.Classify(input);
            var titleOnly = Classifier.Classify(input with { Conditions = [], Keywords = [], Interventions = [] });
            return (record, result, titleOnly);
        }).ToList();

        var report = new List<string> { $"Rule revision {Classifier.Revision}; {rows.Count} bundled source records" };
        foreach (var group in rows.GroupBy(r => r.record.Draft.SourceKey).OrderBy(g => g.Key))
        {
            int stored = 0, kept = 0, sameText = 0, extraTitle = 0, extraFields = 0, sameDomains = 0, excluded = 0;
            var added = new List<string>();
            foreach (var (record, result, titleOnly) in group)
            {
                excluded += result.Excluded ? 1 : 0;
                var mine = result.Classification.Associations.ToDictionary(a => a.StructureId);
                var title = titleOnly.Classification.Associations.Select(a => a.StructureId).ToHashSet();
                foreach (var link in record.RuleAssociations)
                {
                    stored++;
                    if (!mine.TryGetValue(link.StructureId, out var match))
                        continue;
                    kept++;
                    sameText += match.MatchedText == link.MatchedText ? 1 : 0;
                }
                var seedIds = record.RuleAssociations.Select(a => a.StructureId).ToHashSet();
                extraTitle += title.Count(id => !seedIds.Contains(id));
                extraFields += mine.Keys.Count(id => !title.Contains(id) && !seedIds.Contains(id));
                added.AddRange(mine.Values.Where(a => !seedIds.Contains(a.StructureId)).Select(a => $"{a.StructureId} “{a.MatchedText}”"));
                sameDomains += result.Classification.Domains.ToHashSet().SetEquals(record.Domains) ? 1 : 0;
            }
            report.Add($"{group.Key}: {group.Count()} records, {excluded} excluded; stored rule links {stored}, reproduced {kept} " +
                       $"({sameText} with the same matched text); new title links {extraTitle}, new links from other fields {extraFields}; " +
                       $"domains identical for {sameDomains}/{group.Count()}");
            if (added.Count > 0)
                report.Add("  new: " + string.Join(", ", added.GroupBy(a => a).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ×{g.Count()}")));
        }
        output.WriteLine(string.Join(Environment.NewLine, report));

        rows.Should().NotContain(r => r.result.Excluded, "every bundled record passed the same exclusions");
        rows.SelectMany(r => r.record.RuleAssociations.Select(a => (r.record.Draft.Id, a.StructureId, a.MatchedText)))
            .Should().BeSubsetOf(rows.SelectMany(r => r.result.Classification.Associations.Select(a => (r.record.Draft.Id, a.StructureId, a.MatchedText))),
                "the merged rules reproduce every stored title link with its matched text");
    }
}
