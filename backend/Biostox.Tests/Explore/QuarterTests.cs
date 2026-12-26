using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>What changed in a quarter: the calendar, and the counts, lists and newcomers in SQL.</summary>
public sealed class QuarterTests
{
    [Theory]
    [InlineData("2026q4", "2026-10-01", "2026-12-31", "Q4 2026", "2026q3")]
    [InlineData("2027q1", "2027-01-01", "2027-03-31", "Q1 2027", "2026q4")]
    public void AQuarter_HasItsDays_AndOneBeforeIt(string text, string first, string last, string label, string before)
    {
        var quarter = Quarter.Parse(text)!;
        (quarter.First, quarter.Last, quarter.Label, quarter.Before.ToString()).Should().Be((DateOnly.Parse(first), DateOnly.Parse(last), label, before));
        Quarter.Of(quarter.First).Should().Be(quarter);
        Quarter.Of(quarter.Last).Should().Be(quarter);
    }

    [Theory]
    [InlineData("2026q5")]
    [InlineData("2026Q3")]
    [InlineData("26q3")]
    [InlineData("90d")]
    [InlineData("")]
    [InlineData(null)]
    public void WhatIsNoQuarter_IsNull(string? text) => Quarter.Parse(text).Should().BeNull();

    [Fact]
    public void ARunningQuarter_IsComparedWithAsManyDaysOfTheOneBefore()
    {
        QuarterWindow.Of(new Quarter(2026, 4), new DateOnly(2026, 10, 20)).Should().BeEquivalentTo(
            new { From = new DateOnly(2026, 10, 1), Through = new DateOnly(2026, 10, 20), BeforeFrom = new DateOnly(2026, 7, 1), BeforeThrough = new DateOnly(2026, 7, 20) });
        // 91 days are over by 30 June, and the quarter before has only 90.
        QuarterWindow.Of(new Quarter(2026, 2), new DateOnly(2026, 6, 30)).BeforeThrough.Should().Be(new DateOnly(2026, 3, 31));
        QuarterWindow.Of(new Quarter(2026, 3), new DateOnly(2026, 11, 25)).Should().BeEquivalentTo(
            new { Through = new DateOnly(2026, 9, 30), BeforeFrom = new DateOnly(2026, 4, 1), BeforeThrough = new DateOnly(2026, 6, 30) });
    }

    [PostgresFact]
    public async Task AQuarter_CountsWhatHappened_ByTheSourcesDates_AgainstTheOneBefore()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        // The clock is 2026-11-25, so Q4 has 56 days, and Q3's first 56 end on 2026-08-25.
        await WriteAsync(world,
            Study(1, "2026-10-01", "RECRUITING", ["PHASE3"]),
            Study(2, "2026-11-24", "RECRUITING", ["PHASE1", "PHASE2"], sponsor: "New Bio", drug: "Newmab"),
            Study(3, "2026-08-25", "RECRUITING", ["PHASE2"]),
            Study(4, "2026-08-26", "RECRUITING", ["PHASE2"]),
            Study(5, "2024-01-05", "COMPLETED", ["PHASE3"], due: "2026-11", type: "ACTUAL"),
            Study(6, "2024-01-05", "COMPLETED", ["PHASE2"], due: "2026-07-31", type: "ACTUAL"),
            Study(7, "2024-01-05", "RECRUITING", ["PHASE2"], due: "2026-11-01", type: "ESTIMATED"),
            Study(8, "2020-01-05", "COMPLETED", ["PHASE2"], due: "2022-03-01", type: "ACTUAL", results: "2026-10-09"),
            Study(9, "2020-01-05", "COMPLETED", ["PHASE3"], due: "2022-03-01", type: "ACTUAL", results: "2026-10-02"),
            Study(10, "2024-01-05", "RECRUITING", ["PHASE2"], sponsor: "Halted Bio"),
            Study(11, "2024-01-05", "TERMINATED", ["PHASE2"], due: "2026-11-02", type: "ACTUAL"),
            Award("nih-1", "2026-10-05", 100_000), Award("nih-2", "2026-07-05", null), Award("nsf-3", "2026-11-05", 50_000.5),
            Award("nih-4", "2026-09-05", 7_000),
            ExploreWorld.StudyDraft("fda-1", "Newmab for hearts") with
            {
                Kind = DevelopmentKind.Approval, SourceKey = "openfda", EventDate = new DateOnly(2026, 11, 3),
                Facts = new JsonObject { [DevelopmentFacts.Applicant] = "New Bio" }
            });
        await WriteAsync(world, Study(10, "2024-01-05", "TERMINATED", ["PHASE2"], sponsor: "Halted Bio", why: "Slow enrolment"));

        await using var db = world.Context();
        var (window, criteria) = await QuarterWindow.ResolveAsync(new ExploreFilters(), ExploreWorld.Reader(db), world.Clock.GetUtcNow(), default);
        var reader = new QuarterReader(db);
        var review = QuarterReview.Of(window, await reader.ActivityAsync(criteria, window, 1, default), await reader.NewcomersAsync(criteria, window, 10, default));

        (review.Quarter, review.Label, review.Running, review.WatchedSince).Should().Be(("2026q4", "Q4 2026", true, world.Today));
        review.Counts.Select(c => (c.Id, c.Now, c.Before)).Should().Equal(
            ("ClinicalStudy", 2, 1), ("Phase1", 1, 0), ("Phase2", 1, 1), ("Phase3", 1, 0), ("Phase4", 0, 0),
            ("Completed", 1, 1), ("Results", 2, 0), ("Stopped", 1, null), ("ResearchAward", 2, 1), ("Approval", 1, 0));
        review.Dollars.Should().Be(new QuarterDollars(new(1, 1, 100_000m), new(1, 1, 50_000.5m)));
        review.DollarsBefore.Nih.Should().Be(new FundingAmount(1, 0, null), "no amount isn't zero dollars");

        review.Lists.Select(l => (l.Kind, l.Total, l.Items.Single().Id, l.Items.Single().Date)).Should().Equal(
            (QuarterListKind.Approvals, 1, "fda-1", "2026-11-03"),
            (QuarterListKind.Results, 2, Id(9), "2026-10-02"),
            (QuarterListKind.Completed, 1, Id(5), "2026-11"),
            (QuarterListKind.Stopped, 1, Id(10), "2026-11-25"),
            (QuarterListKind.Phase3, 1, Id(1), "2026-10-01"));
        review.Lists[0].Items[0].Organization.Should().Be("New Bio");
        review.Lists[3].Items[0].Should().BeEquivalentTo(new { Organization = "Halted Bio", WhyStopped = "Slow enrolment", Phases = new[] { "Phase2" } });
        review.Newcomers.Select(n => (n.Kind, n.Total, n.Items.Single().Label, n.Items.Single().Studies)).Should().Equal(
            [(SubjectKind.Organization, 1, "New Bio", 1), (SubjectKind.Intervention, 1, "Newmab", 1)], "the others had studies before the quarter");
    }

    [PostgresFact]
    public async Task AFinishedQuarter_IsWhole_AndNarrowedByTheFilters()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world,
            Study(1, "2026-09-30", "RECRUITING", ["PHASE3"]), Study(2, "2026-09-01", "RECRUITING", ["PHASE2"]),
            Study(3, "2026-06-30", "RECRUITING", ["PHASE3"]), Study(4, "2026-10-01", "RECRUITING", ["PHASE3"]), Award("nih-1", "2026-08-05", 1));

        await using var db = world.Context();
        var reader = new QuarterReader(db);
        async Task<QuarterReview> Review(ExploreFilters filters)
        {
            var (window, criteria) = await QuarterWindow.ResolveAsync(filters, ExploreWorld.Reader(db), world.Clock.GetUtcNow(), default);
            return QuarterReview.Of(window, await reader.ActivityAsync(criteria, window, 5, default), []);
        }

        var third = await Review(new(Since: "2026q3", Kinds: ["News"]));
        (third.Running, third.WatchedSince).Should().Be((false, null));
        third.Counts.Where(c => c.Id is "ClinicalStudy" or "ResearchAward").Select(c => (c.Now, c.Before)).Should().Equal((2, 1), (1, 0));
        var late = await Review(new(Since: "2026q3", Study: ["Phase3"]));
        late.Counts.Single(c => c.Id == "ClinicalStudy").Now.Should().Be(1);
        late.Counts.Should().NotContain(c => c.Id == "ResearchAward");

        // Explore's own list for that quarter has the same studies.
        var same = await world.CriteriaAsync(db, new(Since: "2026q3", Kinds: ["ClinicalStudy"]));
        (await ExploreWorld.Reader(db).CountsAsync(same, default)).Total.Should().Be(2);
        var ahead = () => Review(new(Since: "2027q1"));
        (await ahead.Should().ThrowAsync<ExploreFilterException>()).Which.Filter.Should().Be("since");
    }

    [PostgresFact]
    public async Task AStudyThatWasSuspendedAndThenTerminated_StoppedInTheFirstOfTheTwoQuarters()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world, Study(1, "2024-01-05", "RECRUITING", ["PHASE2"]), Study(2, "2024-01-05", "RECRUITING", ["PHASE2"]));
        await WriteAsync(world, Study(1, "2024-01-05", "SUSPENDED", ["PHASE2"]), Study(2, "2024-01-05", "SUSPENDED", ["PHASE2"]));
        await WriteAsync(world, Study(1, "2024-01-05", "TERMINATED", ["PHASE2"]), Study(2, "2024-01-05", "RECRUITING", ["PHASE2"]));
        await WriteAsync(world, Study(2, "2024-01-05", "WITHDRAWN", ["PHASE2"]));
        await using var db = world.Context();
        // The first change of both was in the third quarter; the others come today, in the fourth.
        await db.DevelopmentChanges.Where(c => c.Before == "RECRUITING" && c.After == "SUSPENDED")
            .ExecuteUpdateAsync(c => c.SetProperty(x => x.DetectedAt, new DateTimeOffset(2026, 7, 1, 9, 0, 0, TimeSpan.Zero)));

        var (window, criteria) = await QuarterWindow.ResolveAsync(new ExploreFilters(), ExploreWorld.Reader(db), world.Clock.GetUtcNow(), default);
        var review = QuarterReview.Of(window, await new QuarterReader(db).ActivityAsync(criteria, window, 5, default), []);

        var stopped = review.Counts.Single(c => c.Id == "Stopped");
        (stopped.Now, stopped.Before).Should().Be((1, 2), "the second study went on and stopped again");
        review.Lists.Single(l => l.Kind == QuarterListKind.Stopped).Items.Single().Id.Should().Be(Id(2));
    }

    private static string Id(int n) => $"ctg-nct0950{n:0000}";

    private static DevelopmentDraft Study(int n, string posted, string status, string[] phases, string sponsor = "Acme Bio", string? drug = null,
        string? due = null, string? type = null, string? results = null, string? why = null)
    {
        var facts = new JsonObject
        {
            [DevelopmentFacts.Phases] = new JsonArray(phases.Select(p => (JsonNode)p).ToArray()), [DevelopmentFacts.Status] = status, [DevelopmentFacts.Sponsor] = sponsor
        };
        foreach (var (fact, value) in new[]
                 {
                     (DevelopmentFacts.PrimaryCompletionDate, due), (DevelopmentFacts.PrimaryCompletionDateType, type),
                     (DevelopmentFacts.ResultsFirstPostedDate, results), (DevelopmentFacts.WhyStopped, why)
                 })
            if (value is not null)
                facts[fact] = value;
        if (results is not null)
            facts[DevelopmentFacts.HasResults] = true;
        var draft = ExploreWorld.StudyDraft(Id(n), $"Study {n}", sponsor) with { Facts = facts, EventDate = DateOnly.Parse(posted) };
        return drug is null ? draft : draft with { Subjects = [.. draft.Subjects, new DraftSubject(SubjectKind.Intervention, drug, "Intervention")] };
    }

    private static DevelopmentDraft Award(string id, string day, double? usd) => ExploreWorld.StudyDraft($"ctg-{id}", $"Award {id}") with
    {
        Id = id, Kind = DevelopmentKind.ResearchAward, SourceKey = id[..3], NativeId = id[4..], EventDate = DateOnly.Parse(day),
        Facts = usd is null ? [] : new JsonObject { [DevelopmentFacts.Amount] = usd }
    };

    private static async Task WriteAsync(ExploreWorld world, params DevelopmentDraft[] drafts)
    {
        await using var db = world.Context();
        await world.Writer(db).UpsertAsync(drafts.Select(d => new ClassifiedDraft(d,
            DevelopmentClassification.None with { Study = d.Kind == DevelopmentKind.ClinicalStudy ? StudyFilters.Of(d.Facts) : [] })).ToList());
    }
}
