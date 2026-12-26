using System.Net;
using System.Text.Json.Nodes;
using System.Web;
using Biostox.Application.Catalogs;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Follows;
using Biostox.Application.Ingestion;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Follows;
using Biostox.Infrastructure.Ingestion;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using static Biostox.Application.Ingestion.TrialSweeps;

namespace Biostox.Tests.Ingestion;

public class TrialSweepTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(Recorded.RecordedAt.UtcDateTime);

    private sealed class Trials(DateOnly? horizon, params string[] ids) : ITrialDirectory
    {
        public Task<IReadOnlySet<string>> KnownAsync(IReadOnlyCollection<string> asked, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>>(ids.Select(DevelopmentIds.ClinicalTrial).Intersect(asked).ToHashSet());

        public Task<DateOnly?> LiveFromAsync(CancellationToken cancellationToken) => Task.FromResult(horizon);

        public Task<IReadOnlyList<StoredStudy>> NextAsync(string? after, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StoredStudy>>(ids.Select(id => new StoredStudy(DevelopmentIds.ClinicalTrial(id), id))
                .Where(d => string.CompareOrdinal(d.DevelopmentId, after) > 0).OrderBy(d => d.DevelopmentId).Take(take).ToList());
    }

    [Fact]
    public void IndependentPacedSchedules_RespectTheSourceSwitch()
    {
        var options = Recorded.Options();
        var schedule = new IngestionSources(options, Recorded.Client(_ => Recorded.Ok("")).Client, TimeProvider.System,
            Recorded.Gazetteer, new BioToolsVocabulary(), studies: new Trials(null));
        var jobs = schedule.Enabled().ToDictionary(s => s.Adapter.Key);
        jobs[HistoryKey].Should().Match<IngestionSource>(j => j.MaxPagesPerRun == 50 && j.Interval == TimeSpan.FromHours(6) && !j.Paced,
            "loading goes on every poll; only the checks for changes wait");
        jobs[RefreshKey].Should().Match<IngestionSource>(j => j.MaxPagesPerRun == 5 && j.Interval == TimeSpan.FromMinutes(15) && j.Paced);
        options.Value.Sources.ClinicalTrials.Enabled = false;
        schedule.Enabled().Select(s => s.Adapter.Key).Should().NotContain([RefreshKey, HistoryKey]);
    }

    [Fact]
    public async Task KnownSweep_UsesExactStoredAndReviewedIds_ResumesAndReportsMissing()
    {
        var directory = new Trials(null, Enumerable.Range(1, 100).Select(n => $"NCT{n:00000000}").ToArray());
        var (client, handler) = Recorded.Client(_ => Recorded.Ok(Recorded.Read("ctgov-seed-study.json")));
        TrialRefreshAdapter Worker() => new(client, Recorded.Options(), new TestClock(Recorded.RecordedAt), directory,
            ["NCT07911553", "NCT00000001", "NCT00000001", "invalid"]);
        var first = await Worker().FetchAsync(SourceCursor.Start, default);
        first.Drafts.Should().BeEmpty("the answer named an id outside this batch");
        var query = HttpUtility.ParseQueryString(handler.Requests[0].RequestUri!.Query);
        query["filter.ids"]!.Split(',').Should().HaveCount(100);
        query["filter.advanced"].Should().BeNull();
        query["pageSize"].Should().Be("200", "a full page always comes with a token for the next one");
        first.Done.Should().BeFalse();
        Read<Refresh>(first.Next!.Value)!.Checked.Should().Be(100);
        var second = await Worker().FetchAsync(first.Next!, default);
        HttpUtility.ParseQueryString(handler.Requests[1].RequestUri!.Query)["filter.ids"].Should().Be("NCT07911553");
        var study = second.Drafts.Should().ContainSingle().Which;
        study.IsBackfill.Should().BeTrue();
        study.ContentHash().Should().Be((study with { IsBackfill = false }).ContentHash());
        study.EventDate.Should().Be(new DateOnly(2026, 11, 2));
        Read<Refresh>(second.Next!.Value).Should().Be(new Refresh(Completed: Recorded.RecordedAt, LastMissing: 100));
        await Worker().FetchAsync(second.Next!, default);
        handler.Requests[2].RequestUri.Should().Be(handler.Requests[0].RequestUri);
    }

    [Fact]
    public async Task ExactRefresh_PicksTheLatestOfRepeatedStudyIds()
    {
        var body = JsonNode.Parse(Recorded.Read("ctgov-seed-study.json"))!;
        var studies = body["studies"]!.AsArray();
        var old = studies[0]!.DeepClone();
        old["protocolSection"]!["statusModule"]!["lastUpdatePostDateStruct"]!["date"] = "2025-01-01";
        studies.Insert(0, old);
        var (client, _) = Recorded.Client(_ => Recorded.Ok(body.ToJsonString()));
        var worker = new TrialRefreshAdapter(client, Recorded.Options(), new TestClock(Recorded.RecordedAt),
            new Trials(null, "NCT07911553"), []);

        var result = await worker.FetchAsync(SourceCursor.Start, default);
        result.Drafts.Single().Facts[DevelopmentFacts.LastUpdatedDate]!.ToString().Should().StartWith("2026-");
        result.Skipped.Should().Be(1);
        Read<Refresh>(result.Next!.Value)!.LastMissing.Should().Be(0);
    }

    [Fact]
    public async Task ATokenAfterEveryRequestedStudy_IsNotAPartialBatch_ButAMissingOneIs()
    {
        var body = JsonNode.Parse(Recorded.Read("ctgov-seed-study.json"))!;
        body["nextPageToken"] = "more";
        var (client, _) = Recorded.Client(_ => Recorded.Ok(body.ToJsonString()));
        TrialRefreshAdapter Worker(params string[] ids) => new(client, Recorded.Options(), new TestClock(Recorded.RecordedAt), new Trials(null, ids), []);

        var whole = await Worker("NCT07911553").FetchAsync(SourceCursor.Start, default);
        whole.Drafts.Should().ContainSingle();
        whole.Done.Should().BeTrue();

        var partial = () => Worker("NCT07911553", "NCT07911554").FetchAsync(SourceCursor.Start, default);
        (await partial.Should().ThrowAsync<SourceFetchException>()).Which.Message.Should().Contain("partial batch");
    }

    /// <summary>The recorded study as a company's Phase 3 study first posted and updated on the given days.</summary>
    private static JsonNode Study(string nct, string posted, string updated, string status = "RECRUITING", string sponsor = "INDUSTRY")
    {
        var study = JsonNode.Parse(Recorded.Read("ctgov-seed-study.json"))!["studies"]![0]!.DeepClone();
        var protocol = study["protocolSection"]!;
        protocol["identificationModule"]!["nctId"] = nct;
        protocol["statusModule"]!["overallStatus"] = status;
        protocol["statusModule"]!["studyFirstPostDateStruct"]!["date"] = posted;
        protocol["statusModule"]!["lastUpdatePostDateStruct"]!["date"] = updated;
        protocol["sponsorCollaboratorsModule"]!["leadSponsor"]!["class"] = sponsor;
        return study;
    }

    private static HttpResponseMessage Page(string? token, params JsonNode[] studies)
    {
        var body = new JsonObject { ["studies"] = new JsonArray(studies) };
        if (token is not null)
            body["nextPageToken"] = token;
        return Recorded.Ok(body.ToJsonString());
    }

    [Fact]
    public async Task OlderStudies_LoadCompanysActiveTrialsFirst_ThenEndedOnes_ThenEveryActiveOne_ThenThoseWithResults_ThenOnlyChanges()
    {
        var horizon = new DateOnly(2026, 11, 15);
        var clock = new TestClock(Recorded.RecordedAt);
        var reported = Study("NCT00000011", "2005-05-01", "2018-06-01", "COMPLETED");
        reported["hasResults"] = true;
        var answers = new Queue<HttpResponseMessage>(
        [
            Page("alpha+beta/=", Study("NCT00000001", "2026-10-01", "2026-11-01"), Study("NCT00000002", "2012-05-01", "2026-11-01", "COMPLETED")),
            Page(null, Study("NCT00000003", "2009-05-01", "2025-11-01")),
            Page(null, Study("NCT00000004", "2015-05-01", "2026-06-01", "TERMINATED")),
            Page(null, Study("NCT00000005", "2024-05-01", "2026-06-01", sponsor: "OTHER"), Study("NCT00000006", "2010-05-01", "2026-06-01", sponsor: "OTHER")),
            Page(null, reported, Study("NCT00000012", "2005-05-01", "2018-06-01", "COMPLETED")),
            Page(null, Study("NCT00000006", "2010-05-01", "2026-12-06", sponsor: "OTHER"), Study("NCT00000007", "2011-05-01", "2026-12-06", sponsor: "OTHER"),
                Study("NCT00000008", "2012-05-01", "2026-12-06", "COMPLETED"), Study("NCT00000009", "2025-05-01", "2026-12-06", sponsor: "OTHER")),
        ]);
        var (client, handler) = Recorded.Client(_ => answers.Dequeue());
        var options = Recorded.Options();
        TrialHistoryAdapter Worker(DateOnly? start) => new(client, options, clock, new Trials(start, "NCT00000007"));
        var query = (int i) => HttpUtility.ParseQueryString(handler.Requests[i].RequestUri!.Query);

        var idle = await Worker(null).FetchAsync(SourceCursor.Start, default);
        (idle.Waiting, idle.Done).Should().Be((true, false), "the next poll tries again, not the next interval");
        handler.Requests.Should().BeEmpty("wait for the live cursor rather than guessing the range");

        var first = await Worker(horizon).FetchAsync(idle.Next!, default);
        first.Drafts.Should().ContainSingle(d => d.NativeId == "NCT00000001", "a completed study belongs to a later pass").Which.IsBackfill.Should().BeTrue();
        first.Done.Should().BeFalse();
        query(0)["filter.advanced"].Should().Contain("AREA[StudyFirstPostDate]RANGE[1999-01-01,2026-11-14]").And.Contain("INTERVENTIONAL")
            .And.Contain("AREA[LeadSponsorClass]INDUSTRY AND (AREA[Phase]PHASE2 OR AREA[Phase]PHASE3)");
        query(0)["filter.overallStatus"].Should().Contain("RECRUITING").And.NotContain("COMPLETED");
        query(0)["sort"].Should().Be("StudyFirstPostDate:desc");

        var second = await Worker(horizon).FetchAsync(first.Next!, default);
        second.Drafts.Should().ContainSingle(d => d.NativeId == "NCT00000003");
        query(1)["pageToken"].Should().Be("alpha+beta/=");
        query(1)["filter.advanced"].Should().Be(query(0)["filter.advanced"], "a token belongs to its request");

        var ended = await Worker(horizon).FetchAsync(second.Next!, default);
        ended.Drafts.Should().ContainSingle(d => d.NativeId == "NCT00000004");
        query(2)["filter.overallStatus"].Should().Be("COMPLETED,TERMINATED,WITHDRAWN");
        query(2)["filter.advanced"].Should().Contain("AREA[LastUpdatePostDate]RANGE[2024-12-07,MAX]");

        var active = await Worker(horizon).FetchAsync(ended.Next!, default);
        active.Drafts.Should().ContainSingle(d => d.NativeId == "NCT00000005", "the other one is older than the depth");
        active.Done.Should().BeFalse();
        query(3)["filter.advanced"].Should().Contain("AREA[StudyFirstPostDate]RANGE[2021-12-08,2026-11-14]").And.NotContain("INDUSTRY");

        var results = await Worker(horizon).FetchAsync(active.Next!, default);
        results.Drafts.Should().ContainSingle(d => d.NativeId == "NCT00000011");
        results.Done.Should().BeFalse();
        query(4)["filter.advanced"].Should().Contain("AREA[StudyFirstPostDate]RANGE[1999-01-01,2026-11-14]").And.Contain("INDUSTRY")
            .And.EndWith("AREA[HasResults]true");
        query(4)["filter.overallStatus"].Should().BeNull();

        var changed = await Worker(horizon).FetchAsync(results.Next!, default);
        changed.Drafts.Select(d => d.NativeId).Should().Equal(["NCT00000007", "NCT00000008", "NCT00000009"],
            "stored, a company's, and within the depth; NCT00000006 is none of them");
        changed.Done.Should().BeTrue();
        query(5)["filter.advanced"].Should().Contain("AREA[LastUpdatePostDate]RANGE[2026-12-06,MAX]");
        query(5)["filter.overallStatus"].Should().BeNull("a study that ended has changed too");
        query(5)["sort"].Should().Be("LastUpdatePostDate:asc");

        clock.Advance(TimeSpan.FromDays(3));
        answers.Enqueue(Page(null));
        var again = await Worker(horizon).FetchAsync(changed.Next!, default);
        query(6)["filter.advanced"].Should().Contain("AREA[LastUpdatePostDate]RANGE[2026-12-06,MAX]", "from the day the last check began, less one");
        Read<History>(again.Next!.Value)!.Checked.Should().Be(Today.AddDays(3));

        // As a version that looked less far back left it.
        var shallow = Write(Read<History>(again.Next.Value)! with { ActiveFrom = new DateOnly(2023, 12, 9) });
        answers.Enqueue(Page(null, Study("NCT00000010", "2022-05-01", "2026-06-01", sponsor: "OTHER")));
        var deeper = await Worker(horizon).FetchAsync(shallow, default);
        deeper.Drafts.Should().ContainSingle();
        query(7)["filter.advanced"].Should().Contain("AREA[StudyFirstPostDate]RANGE[2021-12-08,2023-12-09]", "more depth reads only what wasn't searched");
        Read<History>(deeper.Next!.Value).Should().BeEquivalentTo(new { Pass = TrialPass.Check, ActiveFrom = new DateOnly(2021, 12, 8), Results = true });
    }

    [Fact]
    public async Task ASweepThatIsPastItsPasses_ReadsTheStudiesWithResultsOnce_BeforeItsNextCheck()
    {
        var (client, handler) = Recorded.Client(_ => Page(null));
        var worker = new TrialHistoryAdapter(client, Recorded.Options(), new TestClock(Recorded.RecordedAt), new Trials(new(2026, 11, 15)));
        var stored = new SourceCursor("""{"liveFrom":"2026-11-15","started":"2026-12-01","pass":"Check","activeFrom":"2021-12-02","checked":"2026-12-06"}""");

        var page = await worker.FetchAsync(stored, default);
        page = await worker.FetchAsync(page.Next!, default);

        handler.Requests.Select(r => HttpUtility.ParseQueryString(r.RequestUri!.Query)["filter.advanced"]!.Contains("HasResults")).Should().Equal(true, false);
        Read<History>(page.Next!.Value).Should().BeEquivalentTo(new { Pass = TrialPass.Check, Results = true, Checked = Today });
    }

    [Fact]
    public async Task ARefusedOrOldToken_GoesOnFromTheLastDateStored_AndRepeatedRefusalsFail()
    {
        var horizon = new DateOnly(2026, 11, 15);
        var clock = new TestClock(Recorded.RecordedAt);
        var refuse = false;
        var (client, handler) = Recorded.Client(request => refuse && request.RequestUri!.Query.Contains("pageToken=")
            ? Recorded.Status(HttpStatusCode.BadRequest)
            : Page($"token-{Guid.NewGuid():N}", Study("NCT00000001", "2018-03-04", "2026-11-01")));
        var worker = new TrialHistoryAdapter(client, Recorded.Options(), clock, new Trials(horizon));
        string Asked() => HttpUtility.ParseQueryString(handler.Requests[^1].RequestUri!.Query)["filter.advanced"]!;

        var page = await worker.FetchAsync(SourceCursor.Start, default);
        clock.Advance(TimeSpan.FromHours(9));
        page = await worker.FetchAsync(page.Next!, default);
        handler.Requests.Should().HaveCount(2).And.OnlyContain(r => !r.RequestUri!.Query.Contains("pageToken="), "a night-old token isn't worth sending");
        Asked().Should().Contain("RANGE[1999-01-01,2018-03-04]");

        refuse = true;
        for (var i = 0; i < 2; i++)
        {
            var refused = await worker.FetchAsync(page.Next!, default);
            refused.Drafts.Should().BeEmpty();
            refused.Notice.Should().Contain("refused").And.Contain("2018-03-04");
            page = await worker.FetchAsync(refused.Next!, default);
        }
        var stuck = () => worker.FetchAsync(page.Next!, default);
        (await stuck.Should().ThrowAsync<SourceFetchException>("the same day was refused three times")).Which.Message.Should().Contain("2018-03-04");
    }

    [Fact]
    public async Task ACursorOfTheEarlierSweep_StartsOver_ToFillInWhatItDidNotStore()
    {
        var (client, handler) = Recorded.Client(_ => Page(null));
        var old = new SourceCursor("""{"liveFrom":"2026-11-15","started":"2026-12-01","scannedFrom":"2025-01-01","checked":null,"pending":null}""");
        var page = await new TrialHistoryAdapter(client, Recorded.Options(), new TestClock(Recorded.RecordedAt), new Trials(new(2026, 11, 15)))
            .FetchAsync(old, default);
        handler.Requests.Single().RequestUri!.Query.Should().Contain("INDUSTRY");
        Read<History>(page.Next!.Value)!.Pass.Should().Be(TrialPass.Ended);
    }

    [Fact]
    public async Task EarlierApprovals_AreReadInOneRange_AsBackfill_AndTheSweepStartsOverWhenDone()
    {
        var (client, handler) = Recorded.Client(request => Recorded.Ok(Recorded.Read(
            request.RequestUri!.AbsolutePath switch
            {
                "/drug/drugsfda.json" => "openfda-drugs.json", "/drug/label.json" => "openfda-labels.json", _ => "openfda-devices.json"
            })));
        var clock = new TestClock(Recorded.RecordedAt.AddDays(60));
        var worker = new OpenFdaHistoryAdapter(client, Recorded.Options(), clock, Recorded.Gazetteer);

        var page = await worker.FetchAsync(SourceCursor.Start, default);

        var asked = Uri.UnescapeDataString(handler.Requests[0].RequestUri!.Query);
        asked.Should().Contain("[19380101 TO 20270122]");
        page.Drafts.Should().NotBeEmpty().And.OnlyContain(d => d.IsBackfill && d.SourceKey == "openfda" && d.EventDate <= new DateOnly(2027, 1, 6));
        page.Done.Should().BeFalse();
        var last = OpenFdaAdapter.Empty(new AwardWindow(OpenFdaHistoryAdapter.From, 365 * 200, OpenFdaAdapter.DevicesPart, 0), Today);
        last.Done.Should().BeTrue("the range ends today, so the devices end the sweep");
    }

    [Fact]
    public async Task EarlierAwards_AreReadUpToAMonthAgo_AsBackfill_AndTheSweepStartsOverWhenDone()
    {
        var clock = new TestClock(Recorded.RecordedAt.AddDays(60));
        var (nih, asked) = Recorded.Client(_ => Recorded.Ok(Recorded.Read("nih-page.json")));
        var worker = new AwardHistoryAdapter(new NihReporterAdapter(nih, Recorded.Options(), clock, Recorded.Gazetteer), clock);
        worker.Key.Should().Be("nih-history");

        var page = await worker.FetchAsync(SourceCursor.Start, default);
        asked.RequestBodies.Single().Should().Contain("\"from_date\":\"2024-02-05\"", "three years").And.NotContain("PrincipalInvestigators");
        page.Drafts.Should().NotBeEmpty().And.OnlyContain(d => d.IsBackfill && d.SourceKey == "nih");
        page.Done.Should().BeFalse();

        var (nsf, _) = Recorded.Client(_ => Recorded.Ok("""{"response":{"metadata":{"totalCount":0},"award":[]}}"""));
        worker = new AwardHistoryAdapter(new NsfAwardsAdapter(nsf, Recorded.Options(), clock, Recorded.Gazetteer), clock);
        var last = NsfAwardsAdapter.KeywordGroups(NsfAwardsAdapter.Keywords).Count - 1;
        page = await worker.FetchAsync(new AwardWindow(new DateOnly(2026, 12, 20), 30, last, 0).ToCursor(), default);
        page.Done.Should().BeTrue("the window reaches what the regular source reads");
        page.Next.Should().Be(SourceCursor.Start);
    }

    [Fact]
    public async Task Sources_ProjectActualProgressWithoutPageTokensOrNctLists()
    {
        var live = new SourceState("ctgov", Recorded.RecordedAt);
        live.WithCursor(ClinicalTrialsAdapter.Cursor.Starting(Today.AddDays(-90)));
        live.WithSuccess(Recorded.RecordedAt, 8, Recorded.RecordedAt);
        var history = new SourceState(HistoryKey, Recorded.RecordedAt);
        history.WithCursor(Write(new History(Today.AddDays(-90), Today, TrialPass.Active, Reached: Today.AddDays(-180), Token: "secret")).Value);
        var refresh = new SourceState(RefreshKey, Recorded.RecordedAt);
        refresh.WithCursor(Write(new Refresh("ctg-nct07911553", null, 100)).Value);
        refresh.WithFailure(Recorded.RecordedAt, "http-503: Registry unavailable.", Recorded.RecordedAt);
        var sources = new[] { live, history, refresh }.ToDictionary(s => s.Key, s => new ExploreSourceActivity(s.Key, 0, 0, s));
        Coverage(sources).Should().BeEquivalentTo(new
        {
            LiveFrom = Today.AddDays(-90), LiveCaughtUp = true, ActiveFrom = Today.AddDays(-180),
            Target = Today.AddDays(-1825), RefreshChecked = 100, RefreshError = "Registry unavailable.", Loading = TrialPass.Active
        });
        var reader = new Mock<IExploreReader>();
        reader.Setup(r => r.SourceStatesAsync(default)).ReturnsAsync([live, history, refresh]);
        var freshness = new ExploreFreshnessReader(new IngestionSourceRegistry(Recorded.Options()), reader.Object);
        (await freshness.ReadAsync(default)).Failing.Should().Be(1);
        live.WithFailure(Recorded.RecordedAt, "http-503: Registry unavailable.", Recorded.RecordedAt);
        (await freshness.ReadAsync(default)).Failing.Should().Be(1, "subtasks belong to one registry source");
    }

    [PostgresFact]
    public async Task HistoricalInsert_StaysOutOfNewsAndFreshness_ButLaterStatusChangesAreVisible()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var start = world.Clock.GetUtcNow().AddMinutes(-1);
        await using var db = world.Context();
        var live = new SourceState("ctgov", start);
        live.WithSuccess(start, 0, start);
        db.SourceStates.Add(live);
        await db.SaveChangesAsync();
        var draft = ExploreWorld.StudyDraft("ctg-nct00000001") with { IsBackfill = true, EventDate = new DateOnly(2019, 7, 1) };
        draft.Facts[DevelopmentFacts.LastUpdatedDate] = "2026-11-20";
        var writer = world.Writer(db);
        await writer.UpsertAsync([new(draft, ExploreWorld.HeartClassification)]);
        var feed = new FeedReader(db);
        var criteria = new FeedCriteria(start, [new FeedFollow(Guid.NewGuid(), FollowKind.Structure, "heart")]);
        (await feed.PageAsync(criteria, null, 10, default)).Items.Should().BeEmpty();
        (await feed.CountAsync(criteria, 50, default)).Should().Be(0);
        var activity = await ExploreWorld.Reader(db).SourcesAsync(start, default);
        activity.Single(s => s.Key == "ctgov").Should().BeEquivalentTo(new { NewLast24h = 0, ItemCount = 1 });
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        var next = draft with { Facts = draft.Facts.DeepClone().AsObject() };
        next.Facts[DevelopmentFacts.LastUpdatedDate] = "2026-11-25";
        next.Facts[DevelopmentFacts.Status] = "COMPLETED";
        (await writer.UpsertAsync([new(next, ExploreWorld.HeartClassification)])).Changes.Should().Be(1);
        (await writer.UpsertAsync([new(draft, ExploreWorld.HeartClassification)])).Skipped.Should().Be(1, "an older snapshot cannot roll back a study");
        (await feed.ChangesAsync(criteria, 10, default)).Should().ContainSingle();
        var stored = await db.Developments.AsNoTracking().SingleAsync();
        stored.EventDate.Should().Be(draft.EventDate);
        stored.FirstSeenAt.Should().BeAfter(start);
        stored.Facts.Should().Contain("COMPLETED");
    }
}
