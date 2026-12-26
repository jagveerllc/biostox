using System.Text.Json.Nodes;
using Biostox.Application.Explore.Store;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.MarketData;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Markets;

/// <summary>
/// A company's pipeline: how a stored study reads (stage, status group, clipped lists) and, on PostgreSQL, which of
/// the issuer's records the reader returns (studies and changes; <c>ReadoutsTests</c> covers the upcoming ones).
/// </summary>
public sealed class CompanyPipelineTests
{
    [Theory]
    [InlineData("""{"phases":["PHASE3","PHASE2"]}""", "PHASE3", new[] { "PHASE2", "PHASE3" })]
    [InlineData("""{"phases":["EARLY_PHASE1"]}""", "EARLY_PHASE1", new[] { "EARLY_PHASE1" })]
    [InlineData("""{"phases":["NA"]}""", "NA", new string[0])]
    [InlineData("""{"phases":[]}""", "NA", new string[0])]
    [InlineData("""{"phases":"PHASE2"}""", "NA", new string[0])]
    [InlineData("""{}""", "NA", new string[0])]
    [InlineData("""not json""", "NA", new string[0])]
    [InlineData("""[1,2]""", "NA", new string[0])]
    public void Stage_IsTheFurthestPhase(string facts, string stage, string[] phases)
    {
        var view = PipelineStudies.View(new FactRecord("ctg-nct00000001", "A Study", new DateOnly(2026, 11, 20), facts));

        view.Stage.Should().Be(stage);
        view.Phases.Should().Equal(phases);
    }

    [Theory]
    [InlineData("RECRUITING", "active")]
    [InlineData("NOT_YET_RECRUITING", "active")]
    [InlineData("ACTIVE_NOT_RECRUITING", "active")]
    [InlineData("ENROLLING_BY_INVITATION", "active")]
    [InlineData("COMPLETED", "completed")]
    [InlineData("TERMINATED", "stopped")]
    [InlineData("WITHDRAWN", "stopped")]
    [InlineData("SUSPENDED", "stopped")]
    [InlineData("UNKNOWN", "other")]
    [InlineData(null, "other")]
    public void Statuses_AreGrouped(string? status, string group) => PipelineStatus.Group(status).Should().Be(group);

    [Fact]
    public void A_Study_ReadsItsFacts_AndClipsSourceText()
    {
        var facts = new JsonObject
        {
            [DevelopmentFacts.Phases] = new JsonArray("PHASE1", "PHASE2"),
            [DevelopmentFacts.Status] = "RECRUITING",
            [DevelopmentFacts.Enrollment] = 48,
            [DevelopmentFacts.Interventions] = new JsonArray("Drug A", "Drug A", new string('x', 300), 7, "Drug B"),
            [DevelopmentFacts.Conditions] = new JsonArray("C1", "C2", "C3", "C4", "C5", "C6"),
            [DevelopmentFacts.Sponsor] = "Harbor Bio",
            [DevelopmentFacts.PrimaryCompletionDate] = "2027-03",
            [DevelopmentFacts.PrimaryCompletionDateType] = "ESTIMATED",
            [DevelopmentFacts.CompletionDate] = "2027-09-30",
            [DevelopmentFacts.HasResults] = false
        };

        var view = PipelineStudies.View(new FactRecord("ctg-nct00000001", "A Study", new DateOnly(2026, 11, 20), facts.ToJsonString()));

        view.Should().BeEquivalentTo(new
        {
            Stage = "PHASE2",
            Status = "RECRUITING",
            StatusGroup = "active",
            Enrollment = 48,
            PrimaryCompletionDate = "2027-03",
            PrimaryCompletionDateType = "ESTIMATED",
            CompletionDate = "2027-09-30",
            HasResults = false,
            Sponsor = "Harbor Bio"
        });
        view.Interventions.Should().HaveCount(3);
        view.Interventions[0].Should().Be("Drug A");
        view.Interventions[1].Should().HaveLength(200).And.EndWith("…");
        view.Interventions[2].Should().Be("Drug B");
        view.Conditions.Should().Equal("C1", "C2", "C3", "C4", "C5");

        var bare = PipelineStudies.View(new FactRecord("ctg-nct00000002", "B", new DateOnly(2026, 11, 20),
            """{"enrollment":"many","hasResults":"yes","status":7}"""));
        bare.Should().BeEquivalentTo(new { Status = (string?)null, StatusGroup = "other", Enrollment = (int?)null, HasResults = (bool?)null });
    }

    [PostgresFact]
    public async Task TheReader_ListsTheIssuersStudies_AndChanges()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using (var db = world.Context())
        {
            db.Issuers.Add(new Issuer("ACME", "Nasdaq", "Acme Bio, Inc.", "https://www.sec.gov/", ["Acme Bio"]));
            await db.SaveChangesAsync();
        }

        await WriteAsync(world,
            Study("ctg-nct90000001", "PHASE3", "RECRUITING", primary: "2027-03"),
            Study("ctg-nct90000002", "PHASE1", "RECRUITING", primary: "2026-11"),
            Study("ctg-nct90000003", "PHASE2", "ACTIVE_NOT_RECRUITING", completion: "2027-06-30"),
            Study("ctg-nct90000004", "PHASE2", "COMPLETED", primary: "2026-12-15"),
            Study("ctg-nct90000005", "PHASE1", "RECRUITING", primary: "2026-11-20"),
            Study("ctg-nct90000006", "PHASE3", "RECRUITING", primary: "2028-01"),
            Study("ctg-nct90000007", "PHASE3", "RECRUITING", primary: "2027-01", sponsor: "Someone Else"),
            Study("ctg-nct90000008", "PHASE2", "NOT_YET_RECRUITING", primary: "2027-11-25"),
            Study("ctg-nct90000009", "PHASE2", "NOT_YET_RECRUITING", primary: "2027-11-26"));
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        await WriteAsync(world, Study("ctg-nct90000001", "PHASE3", "RECRUITING", primary: "2027-03", enrollment: 300));

        await using var check = world.Context();
        var reader = new MarketReader(check);
        var records = await reader.CompanyRecordsAsync("ACME", 300, 20, default);

        records.Kinds.Should().Equal(new Dictionary<string, int> { ["ClinicalStudy"] = 8 });
        records.Studies.Select(s => s.Id).Should().BeEquivalentTo(Ids(1, 2, 3, 4, 5, 6, 8, 9));
        records.Changes.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            DevelopmentId = "ctg-nct90000001",
            Field = "enrollment",
            Before = "100",
            After = "300"
        });
        records.Changes[0].Title.Should().Be("Study ctg-nct90000001");

        (await reader.CompanyRecordsAsync("ACME", 2, 0, default)).Should().BeEquivalentTo(
            new { Studies = new[] { new { Id = "ctg-nct90000001" }, new { Id = "ctg-nct90000002" } }, Changes = Array.Empty<object>() });
        var nobody = await reader.CompanyRecordsAsync("NONE", 20, 20, default);
        nobody.Kinds.Should().BeEmpty();
        nobody.Studies.Should().BeEmpty();
    }

    private static string[] Ids(params int[] numbers) => numbers.Select(n => $"ctg-nct9000000{n}").ToArray();

    private static DevelopmentDraft Study(string id, string phase, string status, string? primary = null, string? completion = null,
        int enrollment = 100, string sponsor = "Acme Bio")
    {
        var facts = new JsonObject
        {
            [DevelopmentFacts.Phases] = new JsonArray(phase),
            [DevelopmentFacts.Status] = status,
            [DevelopmentFacts.Enrollment] = enrollment
        };
        if (primary is not null)
            facts[DevelopmentFacts.PrimaryCompletionDate] = primary;
        if (completion is not null)
            facts[DevelopmentFacts.CompletionDate] = completion;
        return ExploreWorld.StudyDraft(id, $"Study {id}", sponsor) with { Facts = facts };
    }

    private static async Task WriteAsync(ExploreWorld world, params DevelopmentDraft[] drafts)
    {
        await using var db = world.Context();
        await world.Writer(db).UpsertAsync(drafts.Select(d => new ClassifiedDraft(d, ExploreWorld.HeartClassification)).ToList());
    }
}
