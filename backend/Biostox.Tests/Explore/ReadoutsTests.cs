using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Follows;
using Biostox.Application.Ingestion;
using Biostox.Application.Markets;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Follows;
using Biostox.Infrastructure.Ingestion;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>Readouts in SQL: active studies by primary completion (else completion) date, within filters and follows.</summary>
public sealed class ReadoutsTests
{
    private static readonly Guid CompanyFollow = Guid.Parse("00000000-0000-4000-8000-0000000000c1");
    private static readonly Guid Watch = Guid.Parse("00000000-0000-4000-8000-0000000000d1");

    [PostgresFact]
    public async Task TheReader_ListsActiveStudiesDueInTheWindow_SoonestFirst_WithinFiltersAndFollows()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using (var db = world.Context())
        {
            db.Issuers.Add(new Issuer("ACME", "Nasdaq", "Acme Bio, Inc.", "https://www.sec.gov/", ["Acme Bio"]));
            await db.SaveChangesAsync();
        }
        // The clock is 2026-11-25: a readout counts from today (or this month, for a month-only date) to the window's end.
        await WriteAsync(world,
            Study(1, "RECRUITING", primary: "2027-03"),
            Study(2, "RECRUITING", primary: "2026-11"),
            Study(3, "ACTIVE_NOT_RECRUITING", completion: "2027-06-30"),
            Study(4, "COMPLETED", primary: "2026-12-15"),
            Study(5, "RECRUITING", primary: "2026-11-20"),
            Study(6, "RECRUITING", primary: "2028-01"),
            Study(7, "RECRUITING", primary: "2027-01", sponsor: "Someone Else"),
            Study(8, "NOT_YET_RECRUITING", primary: "2027-11-25"),
            Study(9, "NOT_YET_RECRUITING", primary: "2027-11-26"),
            Study(10, "TERMINATED", primary: "2027-02"));

        await using var check = world.Context();
        var reader = new FeedReader(check);
        var year = new ReadoutQuery(ReadoutList.Upcoming, world.Today, world.Today.AddDays(365), ExploreCriteria.All, null, 50);

        (await reader.ReadoutsAsync(year, default)).Rows.Select(r => r.Record.Id).Should().Equal(Ids(2, 7, 1, 3, 8));
        (await reader.ReadoutsAsync(year with { Until = world.Today.AddDays(90) }, default)).Rows.Select(r => r.Record.Id).Should().Equal(Ids(2, 7));
        var first = await reader.ReadoutsAsync(year with { Limit = 2 }, default);
        first.Rows.Select(r => r.Record.Id).Should().Equal(Ids(2, 7));
        var second = await reader.ReadoutsAsync(year with { Limit = 2, Cursor = first.NextCursor }, default);
        second.Rows.Select(r => r.Record.Id).Should().Equal(Ids(1, 3));
        second.Total.Should().Be(5);
        var third = await reader.ReadoutsAsync(year with { Limit = 2, Cursor = second.NextCursor }, default);
        (third.Rows.Single().Record.Id, third.Total, third.NextCursor).Should().Be((Id(8), 5, null));

        var acme = new ExploreCriteria(null, null, [], "ACME", null, null, world.Today.AddDays(-30), ["Approval"]);
        var filtered = (await reader.ReadoutsAsync(year with { Filters = acme }, default)).Rows;
        filtered.Select(r => r.Record.Id).Should().Equal(Ids(2, 1, 3, 8), "Explore's time window and kinds don't apply to readouts");
        filtered.Should().OnlyContain(r => r.Companies.SequenceEqual(new[] { "ACME" }) && r.FollowIds.Count == 0);
        filtered[0].Record.FactsJson.Should().Contain("\"primaryCompletionDate\": \"2026-11\"");

        var follows = new List<FeedFollow> { new(CompanyFollow, FollowKind.Company, "ACME"), new(Watch, FollowKind.Development, Id(7)) };
        var followed = (await reader.ReadoutsAsync(year with { Follows = follows }, default)).Rows;
        followed.Select(r => r.Record.Id).Should().Equal(Ids(2, 7, 1, 3, 8));
        followed.Single(r => r.Record.Id == Id(7)).FollowIds.Should().Equal(Watch);
        followed.Single(r => r.Record.Id == Id(1)).FollowIds.Should().Equal(CompanyFollow);
        (await reader.ReadoutsAsync(year with { Follows = [new(Watch, FollowKind.Development, Id(3))] }, default)).Rows
            .Select(r => r.Record.Id).Should().Equal(Ids(3));
        (await reader.ReadoutsAsync(year with { Follows = [] }, default)).Rows.Should().BeEmpty("no follows match nothing");
    }

    [PostgresFact]
    public async Task TheReader_ListsWhatIsOverdue_WaitsForResults_OrStopped_NewestFirst()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        // The clock is 2026-11-25, and the window goes back 90 days, to 2026-08-27.
        await WriteAsync(world,
            Study(1, "RECRUITING", primary: "2026-11-20"),
            Study(2, "RECRUITING", primary: "2026-10", type: "ESTIMATED"),
            Study(3, "RECRUITING", primary: "2026-11", type: "ESTIMATED"),
            Study(4, "RECRUITING", primary: "2026-11-25", type: "ESTIMATED"),
            Study(5, "RECRUITING", primary: "2026-08-26", type: "ESTIMATED"),
            Study(6, "ACTIVE_NOT_RECRUITING", primary: "2026-10-15", type: "ACTUAL"),
            Study(7, "COMPLETED", primary: "2026-11-01", type: "ACTUAL", results: false),
            Study(8, "COMPLETED", primary: "2026-11-02", type: "ACTUAL", results: true),
            Study(9, "COMPLETED", primary: "2026-11-03", type: "ESTIMATED"),
            Study(10, "RECRUITING", primary: "2027-02"),
            Study(11, "RECRUITING", primary: "2027-02"),
            Study(12, "TERMINATED", primary: "2026-11-10", type: "ACTUAL"),
            Study(13, "RECRUITING", primary: "2027-02"));

        await using var check = world.Context();
        var reader = new FeedReader(check);
        async Task<IReadOnlyList<ReadoutRow>> List(ReadoutList list) =>
            (await reader.ReadoutsAsync(new ReadoutQuery(list, world.Today.AddDays(-90), world.Today, ExploreCriteria.All, null, 50), default)).Rows;

        (await List(ReadoutList.Overdue)).Select(r => r.Record.Id).Should()
            .Equal(Ids(1, 2), "a month that isn't over and today haven't passed, and what completed is done");
        (await List(ReadoutList.AwaitingResults)).Select(r => r.Record.Id).Should().Equal(Ids(7, 6));
        (await List(ReadoutList.Stopped)).Should().BeEmpty("a study that had already stopped when it arrived didn't stop now");

        world.Clock.Advance(TimeSpan.FromHours(1));
        await WriteAsync(world, Study(10, "TERMINATED", primary: "2027-02", why: "Business decision"));
        world.Clock.Advance(TimeSpan.FromHours(1));
        await WriteAsync(world, Study(11, "WITHDRAWN", primary: "2027-02"), Study(13, "SUSPENDED", primary: "2027-02"));
        world.Clock.Advance(TimeSpan.FromHours(1));
        await WriteAsync(world, Study(13, "RECRUITING", primary: "2027-02"));

        var stopped = await List(ReadoutList.Stopped);
        stopped.Select(r => r.Record.Id).Should().Equal(Ids(11, 10), "a study that resumed is under way again");
        stopped[1].StoppedAt.Should().Be(world.Clock.GetUtcNow().AddHours(-2));
        PipelineStudies.View(stopped[1].Record).WhyStopped.Should().Be("Business decision");
    }

    [PostgresFact]
    public async Task TheFdaDates_AreAListOfTheirOwn_LinkedToTheCompanyThatFiled()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using (var db = world.Context())
        {
            db.Issuers.Add(new Issuer("ACME", "Nasdaq", "Acme Bio, Inc.", "https://www.sec.gov/", ["Acme Bio"], Cik));
            await db.SaveChangesAsync();
        }
        // The clock is 2026-11-25.
        await WriteAsync(world, Study(1, "RECRUITING", primary: "2027-01", drug: "ACM-101 40 mg"), Decision("2027-03-15"), Decision("2027-02-01", FdaDates.Decided), Decision("2026-11-24"),
            Decision("2026-11-25", drug: null), FdaMeeting("2027-02-08"));

        await using var check = world.Context();
        var reader = new FeedReader(check);
        var ahead = new ReadoutQuery(ReadoutList.FdaDates, world.Today, world.Today.AddDays(365), ExploreCriteria.All, null, 50);
        const string today = $"fda-decision-{Cik}-2026-11-25", march = $"fda-decision-{Cik}-2027-03-15";

        (await reader.ReadoutsAsync(ahead, default)).Rows.Select(r => r.Record.Id).Should()
            .Equal([today, "fda-meeting-2026-1", march], "a decision that was made is no date to wait for");
        (await reader.ReadoutsAsync(ahead with { List = ReadoutList.Upcoming }, default)).Rows.Select(r => r.Record.Id).Should().Equal(Ids(1));

        var acme = (await reader.ReadoutsAsync(ahead with { Filters = ExploreCriteria.All with { Company = "ACME", Study = ["Phase3"] } }, default)).Rows;
        acme.Select(r => r.Record.Id).Should().Equal([today, march], "the company is the one that filed, and study filters don't apply");
        FdaDateView.Of(acme[1].Record).Should().Be(new FdaDateView(march, "FDA decision on Veltorimab", new DateOnly(2026, 11, 20), "DECISION", "2027-03-15",
            DateChanged: false, "Veltorimab", null, null));
        (await reader.ReadoutsAsync(ahead with { Follows = [new(CompanyFollow, FollowKind.Company, "ACME")] }, default)).Rows
            .Should().HaveCount(2).And.OnlyContain(r => r.FollowIds.Contains(CompanyFollow));

        await using var services = new ServiceCollection().AddScoped(_ => world.Context()).BuildServiceProvider();
        var known = await new StoredDecisions(services.GetRequiredService<IServiceScopeFactory>()).ForAsync(Cik, default);
        known.Drugs.Should().Equal(new Dictionary<string, string> { ["ACM-101"] = "ACM-101" });
        known.Known.Should().HaveCount(4).And.Contain(new KnownDecision($"{Cik}-2027-02-01", new(2027, 2, 1), "Veltorimab", new(2026, 11, 20), Decided: true));
    }

    private const string Cik = "0001000001";

    private static DevelopmentDraft Decision(string due, string status = FdaDates.Expected, string? drug = "Veltorimab")
    {
        var facts = new JsonObject
        {
            [DevelopmentFacts.FdaEvent] = FdaDates.Decision, [DevelopmentFacts.DueDate] = due, [DevelopmentFacts.Status] = status,
            [DevelopmentFacts.Cik] = Cik, [DevelopmentFacts.FilingDate] = "2026-11-20"
        };
        if (drug is not null)
            facts[DevelopmentFacts.Drug] = drug;
        return Fda(DevelopmentIds.FdaDecision($"{Cik}-{due}"), $"FDA decision on {drug ?? "an application"}", ExploreSources.SecKey, $"{Cik}-{due}", facts);
    }

    private static DevelopmentDraft FdaMeeting(string due) => Fda("fda-meeting-2026-1", "Drugs Advisory Committee: Veltorimab", ExploreSources.FdaMeetingsKey, "2026-1",
        new JsonObject { [DevelopmentFacts.FdaEvent] = FdaDates.Meeting, [DevelopmentFacts.DueDate] = due, [DevelopmentFacts.Status] = FdaDates.Expected });

    private static DevelopmentDraft Fda(string id, string title, string source, string nativeId, JsonObject facts) =>
        new(id, DevelopmentKind.FdaDate, title, "A date of the FDA's.", $"https://example.org/{nativeId}", "Publisher", source, nativeId, new DateOnly(2026, 11, 20), facts,
            new DraftEvidence("The PDUFA date.", "SourceText", "Form 8-K"), "Public information.", [], []);

    private static string Id(int n) => $"ctg-nct9100{n:0000}";

    private static string[] Ids(params int[] numbers) => numbers.Select(Id).ToArray();

    private static DevelopmentDraft Study(int n, string status, string? primary = null, string? completion = null, string sponsor = "Acme Bio",
        string? type = null, bool? results = null, string? why = null, string? drug = null)
    {
        var facts = new JsonObject { [DevelopmentFacts.Phases] = new JsonArray("PHASE2"), [DevelopmentFacts.Status] = status };
        if (primary is not null)
            facts[DevelopmentFacts.PrimaryCompletionDate] = primary;
        if (completion is not null)
            facts[DevelopmentFacts.CompletionDate] = completion;
        if (type is not null)
            facts[DevelopmentFacts.PrimaryCompletionDateType] = type;
        if (results is not null)
            facts[DevelopmentFacts.HasResults] = results;
        if (why is not null)
            facts[DevelopmentFacts.WhyStopped] = why;
        if (drug is not null)
            facts[DevelopmentFacts.Interventions] = new JsonArray(drug);
        return ExploreWorld.StudyDraft(Id(n), $"Study {n}", sponsor) with { Facts = facts };
    }

    private static async Task WriteAsync(ExploreWorld world, params DevelopmentDraft[] drafts)
    {
        await using var db = world.Context();
        await world.Writer(db).UpsertAsync(drafts.Select(d => new ClassifiedDraft(d, ExploreWorld.HeartClassification)).ToList());
    }
}
