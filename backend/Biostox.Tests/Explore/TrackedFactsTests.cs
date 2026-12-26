using System.Text.Json.Nodes;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Intelligence;
using FluentAssertions;
using Jagveer.Platform.Contracts.Problems;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>Which fact changes the store records (<see cref="TrackedFacts"/>), and how values read as text.</summary>
public sealed class TrackedFactsTests
{
    [Fact]
    public void AStudysTrackedFacts_AreCompared_AsText()
    {
        const string stored = """
            {"status":"RECRUITING","phases":["PHASE2"],"enrollment":100,"completionDate":"2027-06","hasResults":false,
             "conditions":["Heart Failure"],"primaryCompletionDate":"2027-01"}
            """;
        var facts = new JsonObject
        {
            ["status"] = "ACTIVE_NOT_RECRUITING", ["phases"] = new JsonArray("PHASE2", "PHASE3"), ["enrollment"] = 100,
            ["completionDate"] = "2027-06", ["hasResults"] = true, ["conditions"] = new JsonArray("Heart Failure", "Anemia"),
            ["primaryCompletionDate"] = "2027-01"
        };

        TrackedFacts.Diff(DevelopmentKind.ClinicalStudy, stored, facts).Should().Equal(
            new FactChange("status", "RECRUITING", "ACTIVE_NOT_RECRUITING"),
            new FactChange("phases", "PHASE2", "PHASE2, PHASE3"),
            new FactChange("hasResults", "false", "true"));
    }

    [Fact]
    public void NumbersCompareTheSame_ParsedOrBuilt()
    {
        TrackedFacts.Diff(DevelopmentKind.ResearchAward, """{"amount":1250000,"endDate":"2028-05-31"}""",
            new JsonObject { ["amount"] = 1250000, ["endDate"] = "2028-05-31" }).Should().BeEmpty();
        TrackedFacts.Diff(DevelopmentKind.ResearchAward, """{"amount":1250000,"endDate":"2028-05-31"}""",
            new JsonObject { ["amount"] = 1300000L, ["endDate"] = "2029-05-31" }).Should().Equal(
            new FactChange("amount", "1250000", "1300000"), new FactChange("endDate", "2028-05-31", "2029-05-31"));
    }

    [Fact]
    public void AFactTheStoredContentLacked_IsNoChange_UnlessItsAppearanceIsTheNews()
    {
        // A newer adapter that starts reading a fact must not report it for every stored record.
        TrackedFacts.Diff(DevelopmentKind.ClinicalStudy, """{"status":"RECRUITING"}""",
            new JsonObject { ["status"] = "RECRUITING", ["hasResults"] = true, ["primaryCompletionDate"] = "2027-01" }).Should().BeEmpty();
        // A preprint's journal version appearing is the news.
        TrackedFacts.Diff(DevelopmentKind.Preprint, """{"version":"1"}""",
            new JsonObject { ["version"] = "2", ["publishedDoi"] = "10.1038/s41586-026-00001-1" }).Should().Equal(
            new FactChange("version", "1", "2"), new FactChange("publishedDoi", null, "10.1038/s41586-026-00001-1"));
        // A fact a source stops sending isn't reported as removed.
        TrackedFacts.Diff(DevelopmentKind.ClinicalStudy, """{"status":"RECRUITING","enrollment":100}""",
            new JsonObject { ["status"] = "RECRUITING" }).Should().BeEmpty();
    }

    [Fact]
    public void KindsWithoutTrackedFacts_AndUnreadableStoredFacts_HaveNoChanges()
    {
        TrackedFacts.Diff(DevelopmentKind.Announcement, """{"status":"a"}""", new JsonObject { ["status"] = "b" }).Should().BeEmpty();
        TrackedFacts.Diff(DevelopmentKind.ClinicalStudy, "not json", new JsonObject { ["status"] = "b" }).Should().BeEmpty();
        TrackedFacts.Diff(DevelopmentKind.ClinicalStudy, "[]", new JsonObject { ["status"] = "b" }).Should().BeEmpty();
    }

    [Fact]
    public void AChange_KeepsItsValuesWithinTheirLimits()
    {
        var change = DevelopmentChange.Create("ctg-nct00000001", "status", new string('a', 600), "b", DateTimeOffset.UnixEpoch);
        change.Before.Should().HaveLength(DevelopmentChange.MaxValueLength).And.EndWith("…");
        FluentActions.Invoking(() => DevelopmentChange.Create("ctg-nct00000001", "status", "a", "a", DateTimeOffset.UnixEpoch))
            .Should().Throw<RuleException>();
        FluentActions.Invoking(() => DevelopmentChange.Create("", "status", "a", "b", DateTimeOffset.UnixEpoch))
            .Should().Throw<ArgumentException>();
    }
}
