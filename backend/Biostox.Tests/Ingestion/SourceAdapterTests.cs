using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Web;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Biostox.Tests.Explore;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Ingestion;

/// <summary>The adapters against recorded live responses (<see cref="Recorded"/>).</summary>
public class SourceAdapterTests
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(Recorded.RecordedAt.UtcDateTime);

    [Fact]
    public void ClinicalTrials_MapsStudies_AndPagesByToken()
    {
        var cursor = new ClinicalTrialsAdapter.Cursor(new(2026, 12, 4), new(2026, 9, 8), null, null);

        var page = ClinicalTrialsAdapter.Parse(Recorded.Read("ctgov-page.json"), cursor, Today);

        page.Done.Should().BeFalse();
        var next = ClinicalTrialsAdapter.Cursor.Read(page.Next!)!;
        next.Token.Should().Be("next-page");
        next.Newest.Should().Be(new DateOnly(2026, 12, 4));
        next.Since.Should().Be(cursor.Since, "the sweep isn't finished");
        page.Drafts.Select(d => d.Id).Should().Equal("ctg-nct07968233", "ctg-nct07975721", "ctg-nct07976306");

        var study = page.Drafts[1];
        study.Should().BeEquivalentTo(new
        {
            Kind = DevelopmentKind.ClinicalStudy, Url = "https://clinicaltrials.gov/study/NCT07975721", Publisher = "ClinicalTrials.gov",
            SourceKey = "ctgov", NativeId = "NCT07975721", EventDate = new DateOnly(2026, 12, 4), License = ClinicalTrialsAdapter.License
        });
        study.Title.Should().StartWith("A Study to Investigate the Efficacy and Safety of (S)-Pindolol Benzoate");
        study.Summary.Should().StartWith("Registry record NCT07975721, first posted 2026-12-04; sponsor: Actimed Therapeutics Ltd.")
            .And.EndWith("Registration is not evidence of efficacy, approval, or current availability.");
        study.Facts[DevelopmentFacts.SponsorClass]!.GetValue<string>().Should().Be("INDUSTRY");
        study.Facts[DevelopmentFacts.Conditions]!.AsArray().Should().HaveCount(3);
        study.Facts[IngestionFacts.Keywords]!.AsArray().Select(k => k!.GetValue<string>()).Should().Contain("Espindolol");
        study.Facts[IngestionFacts.InterventionTypes]!.AsArray().Select(k => k!.GetValue<string>()).Should().Equal("DRUG");
        study.Subjects.Should().ContainEquivalentOf(new DraftSubject(SubjectKind.Organization, "Actimed Therapeutics Ltd", "Lead sponsor"))
            .And.ContainEquivalentOf(new DraftSubject(SubjectKind.Organization, "Universität Duisburg-Essen", "Collaborator"))
            .And.ContainEquivalentOf(new DraftSubject(SubjectKind.Intervention, "(S)-pindolol benzoate", "Registered intervention"))
            .And.ContainEquivalentOf(new DraftSubject(SubjectKind.Condition, "Cancer Cachexia", "Condition"));
        study.Places.Should().NotBeEmpty().And.OnlyContain(p => p.Role == "Study location" && p.Precision == "exact"
            && p.Locator.StartsWith("protocolSection.contactsLocationsModule.locations["));
        page.Drafts[0].Places.Should().BeEmpty("the study lists no sites");
        study.Places[0].Context.Should().EndWith("3 location records in the study; duplicate coordinates are grouped.");
        page.Drafts.Single(d => d.NativeId == "NCT07976306").Places.Should().ContainSingle()
            .Which.Context.Should().EndWith("1 location record in the study.");
        study.ContentHash().Should().Be(ClinicalTrialsAdapter.Parse(Recorded.Read("ctgov-page.json"), cursor, Today).Drafts[1].ContentHash(),
            "a draft holds nothing that changes between fetches");
    }

    [Fact]
    public void ClinicalTrials_ReadsPrimaryCompletion_AndResults()
    {
        // The fields as CT.gov answers them (checked live on 2026-12-10), added to the recorded seed study.
        var body = JsonNode.Parse(Recorded.Read("ctgov-seed-study.json"))!;
        var study = body["studies"]![0]!;
        var status = study["protocolSection"]!["statusModule"]!;
        status["primaryCompletionDateStruct"] = new JsonObject { ["date"] = "2031-09-01", ["type"] = "ESTIMATED" };
        status["resultsFirstPostDateStruct"] = new JsonObject { ["date"] = "2032-10-15" };
        study["hasResults"] = true;
        var cursor = new ClinicalTrialsAdapter.Cursor(new(2026, 9, 1), new(2026, 9, 1), "token", null);

        var facts = ClinicalTrialsAdapter.Parse(body.ToJsonString(), cursor, Today).Drafts.Single().Facts;

        facts[DevelopmentFacts.PrimaryCompletionDate]!.GetValue<string>().Should().Be("2031-09-01");
        facts[DevelopmentFacts.PrimaryCompletionDateType]!.GetValue<string>().Should().Be("ESTIMATED");
        facts[DevelopmentFacts.ResultsFirstPostedDate]!.GetValue<string>().Should().Be("2032-10-15");
        facts[DevelopmentFacts.HasResults]!.GetValue<bool>().Should().BeTrue();
        // A study recorded without them has none of them.
        var plain = ClinicalTrialsAdapter.Parse(Recorded.Read("ctgov-seed-study.json"), cursor, Today).Drafts.Single().Facts;
        plain.ContainsKey(DevelopmentFacts.HasResults).Should().BeFalse();
        plain.ContainsKey(DevelopmentFacts.PrimaryCompletionDate).Should().BeFalse();
    }

    [Fact]
    public void ClinicalTrials_KeepsWhyAStudyStopped_ItsOtherNames_Arms_Outcomes_AndMeshTerms()
    {
        var study = ClinicalTrialsAdapter.Parse(Recorded.Read("ctgov-stopped-study.json"), Sweep, Today).Drafts.Single();
        var facts = study.Facts;
        facts[DevelopmentFacts.WhyStopped]!.GetValue<string>().Should().Be("Sponsor no longer pursuing trilaciclib for the indication.");
        facts[DevelopmentFacts.OtherNames]!.ToJsonString().Should().Be("""{"Trilaciclib":["Cosela","G1T28"],"Avelumab":["Bavencio"]}""");
        facts[DevelopmentFacts.Arms]!.AsArray().Should().HaveCount(2);
        facts[DevelopmentFacts.Arms]![1]!["type"]!.GetValue<string>().Should().Be("EXPERIMENTAL");
        facts[DevelopmentFacts.PrimaryOutcomes]![0]!["measure"]!.GetValue<string>().Should().StartWith("Number of Participants With Progression-Free");
        facts[DevelopmentFacts.ConditionTerms]!.ToJsonString().Should().Contain("""{"term":"Urinary Bladder Neoplasms","id":"D001749"}""");
        facts[DevelopmentFacts.ConditionAncestors]!.AsArray().Select(a => a!.GetValue<string>()).Should().Contain("D009369").And.OnlyHaveUniqueItems();
        facts[DevelopmentFacts.InterventionTerms]!.AsArray().Should().NotBeEmpty();
        facts[DevelopmentFacts.Purpose]!.GetValue<string>().Should().Be("TREATMENT");
        facts[DevelopmentFacts.MinimumAge]!.GetValue<string>().Should().Be("18 Years");
        facts[DevelopmentFacts.HealthyVolunteers]!.GetValue<bool>().Should().BeFalse();
        facts[DevelopmentFacts.HasResults]!.GetValue<bool>().Should().BeTrue();
    }

    [Fact]
    public void ClinicalTrials_KeepsThePostedValuesOfPrimaryOutcomes_ArmByArm()
    {
        var studies = ClinicalTrialsAdapter.Parse(Recorded.Read("ctgov-results.json"), Sweep, Today).Drafts.ToDictionary(d => d.NativeId!, d => d.Facts);
        JsonObject Results(string nct) => studies[nct][DevelopmentFacts.Results]!.AsObject();

        // A count of participants also has its share of the arm, and the sponsor's comparison stays as it was posted.
        JsonNode.DeepEquals(Results("NCT03574597"), JsonNode.Parse("""
            {
              "primary": 1,
              "outcomes": [{
                "measure": "Participants From Time of Randomization to First Occurrence of a Composite Outcome Measure Consisting of: Cardiovascular (CV) Death, Non-fatal Myocardial Infarction (MI), or Non-fatal Stroke",
                "timeFrame": "From randomisation (week 0) up to 240 weeks",
                "shows": "Participants (share)",
                "unit": "Participants",
                "arms": [{ "title": "Semaglutide", "participants": 8803 }, { "title": "Placebo", "participants": 8801 }],
                "rows": [{ "values": ["569 (6.5%)", "701 (8%)"] }],
                "comparisons": [{
                  "arms": ["Semaglutide", "Placebo"],
                  "estimate": "Hazard Ratio (HR) 0.80 (95% CI 0.72 to 0.89)",
                  "pValue": "< 0.0001",
                  "method": "Regression, Cox"
                }]
              }]
            }
            """)).Should().BeTrue(Results("NCT03574597").ToJsonString());

        // A spread or an interval stands beside its value. NA is what the registry has for a median that wasn't reached.
        var weight = Results("NCT04184622")["outcomes"]![0]!;
        weight["shows"]!.GetValue<string>().Should().Be("Least squares mean (Standard Error)");
        weight["rows"]![0]!["values"]!.ToJsonString().Should().Be("""["-2.4 (0.40)","-16.0 (0.39)","-21.4 (0.39)","-22.5 (0.39)"]""");
        weight["comparisons"]!.AsArray().Should().HaveCount(3);
        var survival = Results("NCT02578680");
        survival["outcomes"]!.AsArray().Select(o => o!["rows"]![0]!["values"]!.ToJsonString()).Should()
            .Equal("""["8.8 (7.6 to 9.2)","4.9 (4.7 to 5.5)"]""", """["NA","11.3 (8.7 to 15.1)"]""");
        survival["primary"]!.GetValue<int>().Should().Be(2, "the secondary outcome beside them isn't kept");
    }

    [Fact]
    public void ClinicalTrials_CutsLongResults_AndLeavesOutWhatHasNoValues()
    {
        var body = JsonNode.Parse(Recorded.Read("ctgov-results.json"))!;
        var outcomes = body["studies"]![0]!["resultsSection"]!["outcomeMeasuresModule"]!["outcomeMeasures"]!.AsArray();
        var first = outcomes[0]!;
        first["classes"] = new JsonArray(Enumerable.Range(1, 15).Select(week => (JsonNode)new JsonObject
        {
            ["title"] = $"Week {week}",
            ["categories"] = new JsonArray(new JsonObject
            {
                ["title"] = "Any",
                ["measurements"] = new JsonArray(new JsonObject { ["groupId"] = "OG001", ["value"] = $"{week}" }, new JsonObject { ["groupId"] = "OG009", ["value"] = "1" })
            })
        }).ToArray());
        var empty = first.DeepClone();
        empty["classes"] = new JsonArray();
        outcomes.Insert(0, empty);
        for (var i = 0; i < 7; i++)
            outcomes.Add(first.DeepClone());

        var results = ClinicalTrialsAdapter.Parse(body.ToJsonString(), Sweep, Today).Drafts[0].Facts[DevelopmentFacts.Results]!;
        results["primary"]!.GetValue<int>().Should().Be(9);
        results["outcomes"]!.AsArray().Should().HaveCount(5);
        var rows = results["outcomes"]![0]!["rows"]!.AsArray();
        rows.Should().HaveCount(12);
        rows[0]!.ToJsonString().Should().Be("""{"title":"Week 1, Any","values":[null,"1 (0%)"]}""");
        results["outcomes"]![0]!["moreRows"]!.GetValue<int>().Should().Be(3);
        ClinicalTrialsAdapter.Parse(Recorded.Read("ctgov-stopped-study.json"), Sweep, Today).Drafts.Single().Facts
            .ContainsKey(DevelopmentFacts.Results).Should().BeFalse();
    }

    [Fact]
    public async Task ClinicalTrials_ARefusedToken_GoesOnFromTheNewestUpdateStored()
    {
        var (client, handler) = Recorded.Client(request => request.RequestUri!.Query.Contains("pageToken=")
            ? Recorded.Status(HttpStatusCode.BadRequest)
            : Recorded.Ok(Recorded.Read("ctgov-page.json")));
        var clock = new TestClock(Recorded.RecordedAt);
        var adapter = new ClinicalTrialsAdapter(client, Recorded.Options(), clock);
        var first = await adapter.FetchAsync(SourceCursor.Start, default);
        var refused = await adapter.FetchAsync(first.Next!, default);
        refused.Notice.Should().Contain("2026-12-04");
        ClinicalTrialsAdapter.Cursor.Read(refused.Next!)!.Since.Should().Be(new DateOnly(2026, 12, 4));
        var next = await adapter.FetchAsync(refused.Next!, default);
        HttpUtility.ParseQueryString(handler.Requests[^1].RequestUri!.Query)["filter.advanced"].Should()
            .StartWith("AREA[LastUpdatePostDate]RANGE[2026-12-04,MAX] AND AREA[StudyFirstPostDate]RANGE[2026-09-08,MAX]");
        next = await adapter.FetchAsync(next.Next!, default);
        next = await adapter.FetchAsync(next.Next!, default);
        var stuck = () => adapter.FetchAsync(next.Next!, default);
        await stuck.Should().ThrowAsync<SourceFetchException>("two restarts at one date without getting past it");
        clock.Advance(TimeSpan.FromHours(6));
        var later = await adapter.FetchAsync(next.Next!, default);
        later.Drafts.Should().NotBeEmpty("an old token isn't sent at all");
    }

    [Fact]
    public void ClinicalTrials_RepeatedPageTokenFailsInsteadOfPollingForever()
    {
        var cursor = Sweep with { Token = "repeated" };
        var parse = () => ClinicalTrialsAdapter.Parse("""{"studies":[],"nextPageToken":"repeated"}""", cursor, Today);
        parse.Should().Throw<SourceFetchException>().Which.Code.Should().Be("invalid-response");
    }

    [Fact]
    public void ClinicalTrials_LastPageEndsTheSweep_AtTheNewestUpdateLessADay()
    {
        var cursor = new ClinicalTrialsAdapter.Cursor(new(2026, 9, 1), new(2026, 9, 1), "token", null);

        var page = ClinicalTrialsAdapter.Parse(Recorded.Read("ctgov-seed-study.json"), cursor, Today);

        page.Done.Should().BeTrue();
        var study = page.Drafts.Should().ContainSingle().Subject;
        study.Id.Should().Be("ctg-nct07911553");
        var lastUpdated = DateOnly.Parse(study.Facts[DevelopmentFacts.LastUpdatedDate]!.GetValue<string>());
        ClinicalTrialsAdapter.Cursor.Read(page.Next!).Should().Be(new ClinicalTrialsAdapter.Cursor(lastUpdated.AddDays(-1), cursor.Horizon, null, null));
    }

    [Fact]
    public async Task ClinicalTrials_FirstRunStartsBackfillDaysBack_AndARejectedTokenRestartsTheSweep()
    {
        var (client, handler) = Recorded.Client(request => request.RequestUri!.Query.Contains("pageToken=")
            ? Recorded.Status(HttpStatusCode.BadRequest, Recorded.Read("ctgov-bad-token.txt"))
            : Recorded.Ok(Recorded.Read("ctgov-page.json")));
        var adapter = new ClinicalTrialsAdapter(client, Recorded.Options(), new TestClock(Recorded.RecordedAt));

        var first = await adapter.FetchAsync(SourceCursor.Start, default);

        var query = HttpUtility.ParseQueryString(handler.Requests[0].RequestUri!.Query);
        handler.Requests[0].RequestUri!.GetLeftPart(UriPartial.Path).Should().Be("https://clinicaltrials.gov/api/v2/studies");
        query["filter.advanced"].Should().Be("AREA[LastUpdatePostDate]RANGE[2026-09-08,MAX] AND AREA[StudyFirstPostDate]RANGE[2026-09-08,MAX] " +
                                             "AND AREA[StudyType]INTERVENTIONAL AND AREA[InterventionType](DRUG OR BIOLOGICAL OR GENETIC OR DIAGNOSTIC_TEST)");
        query["sort"].Should().Be("LastUpdatePostDate:asc");
        query["pageSize"].Should().Be("200");
        query["fields"].Should().Contain("LocationGeoPoint").And.NotContain("Description");
        handler.Requests[0].Headers.UserAgent.ToString().Should().Be(SourceClient.UserAgent);

        var restarted = await adapter.FetchAsync(first.Next!, default);

        restarted.Drafts.Should().BeEmpty();
        restarted.Done.Should().BeFalse();
        ClinicalTrialsAdapter.Cursor.Read(restarted.Next!)!.Token.Should().BeNull();
    }

    [Fact]
    public async Task Failures_BecomeSourceErrors_WithTheSourcesRetryAfter_AndNoUrl()
    {
        var (client, _) = Recorded.Client(_ => Recorded.Status(HttpStatusCode.ServiceUnavailable, "", TimeSpan.FromMinutes(20)));
        var adapter = new ClinicalTrialsAdapter(client, Recorded.Options(), new TestClock(Recorded.RecordedAt));

        var failure = (await adapter.Invoking(a => a.FetchAsync(SourceCursor.Start, default)).Should().ThrowAsync<SourceFetchException>()).Which;

        failure.Code.Should().Be("http-503");
        failure.RetryAfter.Should().Be(TimeSpan.FromMinutes(20));
        failure.Message.Should().Be("ClinicalTrials.gov answered HTTP 503.");

        var (garbled, _) = Recorded.Client(_ => Recorded.Ok("<html>maintenance</html>", "text/html"));
        var invalid = new ClinicalTrialsAdapter(garbled, Recorded.Options(), new TestClock(Recorded.RecordedAt));
        (await invalid.Invoking(a => a.FetchAsync(SourceCursor.Start, default)).Should().ThrowAsync<SourceFetchException>())
            .Which.Code.Should().Be("invalid-response");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, null, 3)]
    [InlineData(HttpStatusCode.ServiceUnavailable, 60, 1)]
    [InlineData(HttpStatusCode.TooManyRequests, null, 1)]
    [InlineData(HttpStatusCode.Forbidden, null, 1)]
    public async Task OnlyAServerError_WithoutATimeToComeBack_IsAskedAgain(HttpStatusCode status, int? retryAfterSeconds, int requests)
    {
        var (client, handler) = Recorded.Client(_ => Recorded.Status(status, "", retryAfterSeconds is { } s ? TimeSpan.FromSeconds(s) : null));

        (await client.Invoking(c => c.GetAsync("sec", "SEC EDGAR", "https://efts.sec.gov/LATEST/search-index", "application/json", default))
            .Should().ThrowAsync<SourceFetchException>()).Which.Code.Should().Be($"http-{(int)status}");

        handler.Requests.Should().HaveCount(requests);
    }

    [Fact]
    public async Task APassingServerError_IsNotSeenByTheAdapter()
    {
        var answers = new Queue<HttpResponseMessage>([Recorded.Status(HttpStatusCode.InternalServerError), Recorded.Status(HttpStatusCode.BadGateway), Recorded.Ok("{}")]);
        var (client, _) = Recorded.Client(_ => answers.Dequeue());

        (await client.GetAsync("sec", "SEC EDGAR", "https://efts.sec.gov/LATEST/search-index", "application/json", default)).Should().Be("{}");
    }

    /// <summary>
    /// Sources run at once, so the spacing is per server: bioRxiv and medRxiv (one server) wait for each other, a
    /// source on another server doesn't wait for either.
    /// </summary>
    [Fact]
    public async Task Requests_AreSpacedPerServer_NotPerSource()
    {
        var sent = new List<(string Host, DateTimeOffset At)>();
        var handler = new Biostox.Tests.TestSupport.FakeHttpMessageHandler(request =>
        {
            lock (sent)
                sent.Add((request.RequestUri!.Host, DateTimeOffset.UtcNow));
            return Recorded.Ok("{}");
        });
        var spacing = TimeSpan.FromMilliseconds(400);
        var client = new SourceClient(Recorded.Http(handler), TimeProvider.System) { Spacing = spacing };

        Task<string> Get(string key, string url) => client.GetAsync(key, key, url, "application/json", default);
        await Task.WhenAll(Get("biorxiv", "https://api.biorxiv.org/details/biorxiv/a"), Get("medrxiv", "https://API.biorxiv.org/details/medrxiv/a"),
            Get("ctgov", "https://clinicaltrials.gov/api/v2/studies"));

        sent.Should().HaveCount(3);
        var shared = sent.Where(s => s.Host == "api.biorxiv.org").Select(s => s.At).Order().ToList();
        (shared[1] - shared[0]).Should().BeGreaterThanOrEqualTo(spacing - TimeSpan.FromMilliseconds(20), "one server, one pace");
        var other = sent.Single(s => s.Host == "clinicaltrials.gov").At;
        (other - shared[0]).Duration().Should().BeLessThan(spacing - TimeSpan.FromMilliseconds(100), "another server doesn't wait");
    }

    [Fact]
    public async Task NihReporter_PostsTheSearch_AndMapsAwardsWithTheirCity()
    {
        var (client, handler) = Recorded.Client(_ => Recorded.Ok(Recorded.Read("nih-page.json")));
        var adapter = new NihReporterAdapter(client, Recorded.Options(), new TestClock(Recorded.RecordedAt), Recorded.Gazetteer);

        var page = await adapter.FetchAsync(SourceCursor.Start, default);

        handler.Requests.Single().Method.Should().Be(HttpMethod.Post);
        handler.Requests.Single().RequestUri!.ToString().Should().Be("https://api.reporter.nih.gov/v2/projects/search");
        var body = JsonNode.Parse(handler.RequestBodies.Single())!;
        body["criteria"]!["award_notice_date"]!["from_date"]!.GetValue<string>().Should().Be("2026-09-08");
        body["criteria"]!["award_notice_date"]!["to_date"]!.GetValue<string>().Should().Be("2026-10-07", "a window is 30 days");
        body["criteria"]!["award_types"]!.AsArray().Select(t => t!.GetValue<string>()).Should().Equal("1");
        body["sort_field"]!.GetValue<string>().Should().Be("appl_id");
        body["limit"]!.GetValue<int>().Should().Be(500);
        body["include_fields"]!.AsArray().Select(f => f!.GetValue<string>()).Should().NotContain(["AbstractText", "PrincipalInvestigators", "ContactPiName"]);

        page.Done.Should().BeFalse();
        AwardWindow.Read(page.Next!).Should().Be(new AwardWindow(new(2026, 9, 8), 30, 0, 3), "2,278 results remain in the window");
        var award = page.Drafts[0];
        award.Should().BeEquivalentTo(new
        {
            Id = "nih-10780774", Kind = DevelopmentKind.ResearchAward, Title = "Immunological Tools for Hypersensitivity Pneumonitis in Machinists",
            Url = "https://reporter.nih.gov/project-details/10780774", Publisher = "NIH RePORTER", SourceKey = "nih", NativeId = "10780774",
            EventDate = new DateOnly(2026, 9, 9)
        });
        award.Summary.Should().Be("NIH RePORTER lists award 1R01OH012668-01 to UNIVERSITY OF CINCINNATI, with award notice dated 2026-09-09. " +
                                  "This is funded research, not evidence that the project has achieved its aims.");
        award.Facts[DevelopmentFacts.Amount]!.GetValue<long>().Should().Be(639074);
        award.Facts[DevelopmentFacts.Institute]!.GetValue<string>().Should().Be("National Institute for Occupational Safety and Health");
        award.Subjects.Should().Equal(new DraftSubject(SubjectKind.Organization, "UNIVERSITY OF CINCINNATI", "Awardee"));
        var place = award.Places.Should().ContainSingle().Subject;
        place.Should().BeEquivalentTo(new { Label = "Cincinnati, OH, United States", Role = "Awardee organization city", Precision = "city" });
        place.Locator.Should().Be("organization.org_city/org_state; Census 2025 Places GEOID 3915000, INTPTLAT/INTPTLONG");
        page.Drafts[1].Facts.ContainsKey(DevelopmentFacts.Amount).Should().BeFalse("RePORTER gave no amount");
    }

    [Fact]
    public void IncompleteAwardPage_CannotAdvancePastOutstandingResults()
    {
        var window = AwardWindow.Starting(Today.AddDays(-90)) with { Offset = 500 };
        var parse = () => NihReporterAdapter.Parse("""{"results":[],"meta":{"total":501}}""", window, Today, Recorded.Gazetteer);
        parse.Should().Throw<SourceFetchException>().Which.Code.Should().Be("invalid-response");
        NihReporterAdapter.Parse("""{"results":[],"meta":{"total":500}}""", window, Today, Recorded.Gazetteer)
            .Next.Should().Be(AwardWindow.Starting(window.From.AddDays(30)).ToCursor());
    }

    [Fact]
    public void AwardWindows_WalkToToday_NarrowWhenTooBig_AndOverlapWhenCaughtUp()
    {
        var window = AwardWindow.Starting(new(2026, 9, 8));
        window.End(Today).Should().Be(new DateOnly(2026, 10, 7));

        window.Next([], 0, 20_000, 15_000, 1, Today, 14).Should().BeEquivalentTo(
            new { Drafts = Array.Empty<DevelopmentDraft>(), Done = false, Next = (window with { Days = 15 }).ToCursor() });
        window.Next([], 0, 0, 15_000, 2, Today, 14).Next.Should().Be((window with { Part = 1 }).ToCursor());
        (window with { Part = 1 }).Next([], 0, 0, 15_000, 2, Today, 14).Next.Should().Be(AwardWindow.Starting(new(2026, 10, 8)).ToCursor());
        var last = AwardWindow.Starting(new(2026, 11, 20));
        var done = last.Next([], 25, 25, 15_000, 1, Today, 14);
        done.Done.Should().BeTrue();
        done.Next.Should().Be(AwardWindow.Starting(Today.AddDays(-14)).ToCursor());
        AwardWindow.Read(new SourceCursor("{\"from\":\"2026-01-01\",\"days\":0}")).Should().BeNull("a damaged cursor restarts the backfill");
    }

    [Fact]
    public async Task Nsf_SearchesKeywordGroupsByAwardDate_AndMapsAwards()
    {
        var (client, handler) = Recorded.Client(_ => Recorded.Ok(Recorded.Read("nsf-page.json")));
        var adapter = new NsfAwardsAdapter(client, Recorded.Options(), new TestClock(Recorded.RecordedAt), Recorded.Gazetteer);

        var page = await adapter.FetchAsync(SourceCursor.Start, default);

        var query = HttpUtility.ParseQueryString(handler.Requests.Single().RequestUri!.Query);
        handler.Requests.Single().RequestUri!.GetLeftPart(UriPartial.Path).Should().Be("https://api.nsf.gov/services/v1/awards.json");
        query["dateStart"].Should().Be("09/08/2026");
        query["dateEnd"].Should().Be("10/07/2026");
        query["rpp"].Should().Be("25");
        query["offset"].Should().Be("0");
        query["keyword"].Should().StartWith("fermentation OR biomanufacturing OR biofuel OR \"synthetic biology\"");
        var groups = NsfAwardsAdapter.KeywordGroups(NsfAwardsAdapter.Keywords);
        groups.Should().HaveCountGreaterThan(1).And.OnlyContain(g => g.Length <= NsfAwardsAdapter.MaxKeywordLength);
        string.Join(" OR ", groups).Should().Contain("\"protein engineering\" OR RNA");
        AwardWindow.Read(page.Next!).Should().Be(new AwardWindow(new(2026, 9, 8), 30, 1, 0), "the next keyword group comes next");

        var award = page.Drafts.Single(d => d.Id == "nsf-2701488");
        award.Should().BeEquivalentTo(new
        {
            Kind = DevelopmentKind.ResearchAward, Url = "https://www.nsf.gov/awardsearch/showAward?AWD_ID=2701488",
            Publisher = "U.S. National Science Foundation", SourceKey = "nsf", NativeId = "2701488", EventDate = new DateOnly(2026, 10, 14)
        });
        award.Facts[DevelopmentFacts.Program]!.GetValue<string>().Should().Be("Genetic Mechanisms, Cross-BIO Activities");
        award.Facts[DevelopmentFacts.Amount]!.GetValue<long>().Should().Be(1200000);
        award.Places.Single().Label.Should().Be("Athens, GA, United States", "the reviewed alias names Athens-Clarke County");
        award.Facts.ToJsonString().Should().NotContainAny("@", "abstract");
    }

    [Fact]
    public void Nsf_ServiceNotifications_AreSourceErrors()
    {
        var parse = () => NsfAwardsAdapter.Parse(Recorded.Read("nsf-error.json"), AwardWindow.Starting(Today), 1, Today, Recorded.Gazetteer);

        parse.Should().Throw<SourceFetchException>().Which.Should().BeEquivalentTo(new { Code = "source-error" });
        parse.Should().Throw<SourceFetchException>().WithMessage("NSF Awards answered AwardAPI-004: There was an error processing your request.*");
    }

    [Fact]
    public void Gazetteer_MatchesOneCensusPlace_OrNothing()
    {
        var gazetteer = Recorded.Gazetteer;
        gazetteer.Find("KINGSTON", "RI", "US").Should().BeEquivalentTo(new { GeoId = "4438980", Name = "Kingston CDP", Latitude = 41.473179, Longitude = -71.524124 });
        gazetteer.Find("Nashville", "tn", "UNITED STATES")!.GeoId.Should().Be("4752006", "a reviewed administrative-name alias");
        gazetteer.Find("Saint Louis", "MO", "USA")!.Name.Should().Be("St. Louis city");
        gazetteer.Find("Cañon City", "CO", "US")!.Name.Should().Be("Cañon City city");
        gazetteer.Find("Cottonwood", "AZ", "US").Should().BeNull("two places share the name");
        gazetteer.Find("Kingston", "RI", "CA").Should().BeNull("only U.S. places are placed");
        gazetteer.Find("Nowhereville", "RI", "US").Should().BeNull();
        gazetteer.Find(null, "RI", "US").Should().BeNull();
        CensusGazetteer.Key("Winston-Salem").Should().Be("winstonsalem");
    }

    [Fact]
    public async Task Feeds_KeepTitleLinkDateAndSummary_UnderCanonicalIds()
    {
        var feed = FeedOptions.Defaults()["fda-press-releases"];
        var (client, _) = Recorded.Client(_ => Recorded.Ok(Recorded.Read("fda-press-releases.xml"), "application/rss+xml"));
        var adapter = new FeedAdapter("fda-press-releases", feed, client, new TestClock(Recorded.RecordedAt));

        var page = await adapter.FetchAsync(SourceCursor.Start, default);

        page.Done.Should().BeTrue();
        page.Next.Should().BeNull();
        page.Drafts.Should().HaveCount(3).And.OnlyContain(d => d.Kind == DevelopmentKind.News && d.SourceKey == "feed:fda-press-releases"
            && d.Publisher == "U.S. Food and Drug Administration" && d.Url.StartsWith("https://www.fda.gov/") && d.Summary.Length <= 500);
        var item = page.Drafts[0];
        item.Id.Should().Be(DevelopmentIds.News(item.Url));
        item.NativeId.Should().Be(item.Url);
        item.Subjects.Should().Equal(new DraftSubject(SubjectKind.Organization, "U.S. Food and Drug Administration", "Publisher"));
        item.Evidence.Should().Be(new DraftEvidence(item.Title, "SourceMetadata", "feed.item.title"));
        item.License.Should().Contain("the article itself is not copied").And.Contain("public domain");

        var news = new FeedAdapter("nsf-news", FeedOptions.Defaults()["nsf-news"], client, new TestClock(Recorded.RecordedAt))
            .Parse(Recorded.Read("nsf-news.xml"), Recorded.RecordedAt).Drafts;
        news.Should().HaveCount(3).And.OnlyContain(d => d.Url.StartsWith("https://www.nsf.gov/news/"));
    }

    [Fact]
    public void Feeds_RefuseNonFeeds_AndSkipUnsafeOrUndatedItems()
    {
        var feed = new FeedOptions { Url = "https://example.org/feed", Publisher = "Example" };
        var adapter = new FeedAdapter("example", feed, Recorded.Client(_ => Recorded.Ok("")).Client, new TestClock(Recorded.RecordedAt));
        const string rss = """
            <rss version="2.0" xmlns:georss="http://www.georss.org/georss"><channel><title>News</title>
            <item><title>A <b>liver</b> study &amp; more</title><link>http://example.org/news/one#top</link>
            <pubDate>Mon, 02 Nov 2026 08:56:06 EST</pubDate><description>&lt;p&gt;Summary text&lt;/p&gt;</description>
            <georss:point>37.4 -122.1</georss:point></item>
            <item><title>Private</title><link>https://10.0.0.1/news</link><pubDate>Mon, 02 Nov 2026 08:56:06 EST</pubDate></item>
            <item><title>Undated</title><link>https://example.org/news/two</link></item>
            <item><title>From the future</title><link>https://example.org/news/three</link><pubDate>Mon, 01 Nov 2027 08:00:00 GMT</pubDate></item>
            </channel></rss>
            """;

        var item = adapter.Parse(rss, Recorded.RecordedAt).Drafts.Should().ContainSingle().Subject;

        item.Title.Should().Be("A liver study & more");
        item.Url.Should().Be("https://example.org/news/one", "a feed-host http link is upgraded and the fragment dropped");
        item.Summary.Should().Be("Summary text");
        item.EventDate.Should().Be(new DateOnly(2026, 11, 2));
        item.Places.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Latitude = 37.4, Longitude = -122.1, Role = "Dateline" });
        adapter.Parse("<!DOCTYPE rss [<!ENTITY x SYSTEM 'file:///etc/passwd'>]>" + rss, Recorded.RecordedAt).Drafts
            .Should().ContainSingle("what a document type declares is never read").Which.Title.Should().Be(item.Title);
        adapter.Invoking(a => a.Parse("<html><body>Not a feed</body></html>", Recorded.RecordedAt))
            .Should().Throw<SourceFetchException>().Which.Code.Should().Be("invalid-response");
        adapter.Canonical(new("https://other.example/news?id=4")).Should().Be("https://other.example/news?id=4");
        adapter.Canonical(new("http://other.example/news")).Should().Be("http://other.example/news", "only the feed's own host is upgraded");
        adapter.Canonical(new("javascript:alert(1)")).Should().BeNull();
    }

    [Fact]
    public void Feeds_ReadAtom_AndLongSummariesAreCut()
    {
        var adapter = new FeedAdapter("example", new FeedOptions { Url = "https://example.org/atom", Publisher = "Example" },
            Recorded.Client(_ => Recorded.Ok("")).Client, new TestClock(Recorded.RecordedAt));
        var atom = $"""
            <feed xmlns="http://www.w3.org/2005/Atom"><title>Feed</title><entry><id>one</id><title>Cell therapy update</title>
            <published>2026-11-02T12:00:00Z</published><link rel="alternate" href="https://example.org/one"/>
            <summary>{new string('x', 900)}</summary></entry></feed>
            """;

        var item = adapter.Parse(atom, Recorded.RecordedAt).Drafts.Single();

        item.Url.Should().Be("https://example.org/one");
        item.Summary.Should().HaveLength(500).And.EndWith("…");
    }

    [Theory]
    [InlineData(new[] { "WITHDRAWN", "RECRUITING" }, true)]
    [InlineData(new[] { "NOT_YET_RECRUITING", "COMPLETED" }, false)]
    [InlineData(new[] { "COMPLETED", null }, null)]
    public void AStudysPlace_SaysWhetherAnyOfItsLocationsRecruits(string?[] statuses, bool? recruiting)
    {
        var locations = statuses.Select(status => $$"""{ "status": {{(status is null ? "null" : $"\"{status}\"")}}, "city": "Boston", "geoPoint": { "lat": 42.36, "lon": -71.05 } }""");
        var study = Study("NCT00000001").Replace("""{ "city": "Boston", "geoPoint": { "lat": 42.36, "lon": -71.05 } }""", string.Join(", ", locations));

        ClinicalTrialsAdapter.Parse(Studies(study), Sweep, Today).Drafts.Single().Places.Should().ContainSingle().Which.Recruiting.Should().Be(recruiting);
    }

    private static readonly ClinicalTrialsAdapter.Cursor Sweep = new(new(2026, 12, 1), new(2026, 9, 1), null, null);

    private static string Study(string nct, string firstPosted = "2026-12-01", string lastUpdate = "2026-12-02", string title = "A Study of X") => $$"""
        { "protocolSection": {
            "identificationModule": { "nctId": "{{nct}}", "briefTitle": "{{title}}" },
            "statusModule": { "studyFirstPostDateStruct": { "date": "{{firstPosted}}" }, "lastUpdatePostDateStruct": { "date": "{{lastUpdate}}" } },
            "contactsLocationsModule": { "locations": [ { "city": "Boston", "geoPoint": { "lat": 42.36, "lon": -71.05 } } ] } } }
        """;

    private static string Studies(params string[] studies) => $$"""{ "studies": [ {{string.Join(", ", studies)}} ] }""";

    private static FeedAdapter ExampleFeed(SourceClient? client = null) => new("example",
        new FeedOptions { Url = "https://example.org/feed", Publisher = "Example" }, client ?? Recorded.Client(_ => Recorded.Ok("")).Client,
        new TestClock(Recorded.RecordedAt));

    private static string Nested(int depth) =>
        "<rss><channel><item><title>" + string.Concat(Enumerable.Repeat("<b>", depth)) + "x" + string.Concat(Enumerable.Repeat("</b>", depth)) +
        "</title><link>https://example.org/a</link><pubDate>Mon, 30 Nov 2026 10:00:00 GMT</pubDate></item></channel></rss>";

    /// <summary>
    /// Wave-2 review F1: 60,000 nested elements (410 KB) overflowed the stack and killed the process; 20,000 took 2 s
    /// (load time grew with depth squared). A linear pass refuses the feed first, on the default stack.
    /// </summary>
    [Theory]
    [InlineData(60_000)]
    [InlineData(250_000)]
    public void Feeds_NestedTooDeep_AreRefusedBeforeAnyTreeIsBuilt(int depth)
    {
        var body = Nested(depth);
        var watch = Stopwatch.StartNew();

        ExampleFeed().Invoking(a => a.Parse(body, Recorded.RecordedAt)).Should().Throw<SourceFetchException>()
            .Which.Code.Should().Be("invalid-response");

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        ExampleFeed().Parse(Nested(20), Recorded.RecordedAt).Drafts.Should().ContainSingle().Which.Title.Should().Be("x");
    }

    [Fact]
    public async Task Feeds_ReadAtMost2MB()
    {
        FeedAdapter.Limits.MaxBytes.Should().Be(2 * 1024 * 1024);
        var big = "<rss><channel>" + new string(' ', FeedAdapter.Limits.MaxBytes) + "</channel></rss>";
        var (client, _) = Recorded.Client(_ => Recorded.Ok(big, "application/rss+xml"));

        var tooBig = await ExampleFeed(client).Invoking(a => a.FetchAsync(SourceCursor.Start, default)).Should().ThrowAsync<SourceFetchException>();

        tooBig.Which.Code.Should().Be("refused");
    }

    /// <summary>Wave-2 review F2: NUL (escaped in a feed, or as a JSON escape), invalid XML characters and lone surrogates.</summary>
    [Fact]
    public void HostileCharacters_AreCleanedOrDropped_NeverFatal()
    {
        const string rss = """
            <rss><channel>
            <item><title>Gene&#1; therapy</title><link>https://example.org/one</link><pubDate>Mon, 30 Nov 2026 10:00:00 GMT</pubDate>
            <description>A &amp;#0; summary</description></item>
            </channel></rss>
            """;
        var item = ExampleFeed().Parse(rss, Recorded.RecordedAt).Drafts.Should().ContainSingle().Subject;
        item.Title.Should().Be("Gene therapy", "a character XML forbids doesn't fail the feed");
        item.Summary.Should().Be("A summary");

        var page = ClinicalTrialsAdapter.Parse(Studies(Study("NCT00000001", title: "Bad \\ud800 title"),
            Study("NCT00000002", title: "Nul\\u0000 title"), Study("NCT00000003", title: "\\udc00\\u0000"),
            Study("NCT00000004", title: "Form\\ffeed")), Sweep, Today);

        page.Drafts.Select(d => d.Title).Should().Equal("Bad \uFFFD title", "Nul title", "\uFFFD", "Form feed");
        var notice = () => NsfAwardsAdapter.Parse("""{ "response": { "serviceNotification": [ { "notificationCode": "E\u0000", "notificationMessage": "bad\u0000 \ud800" } ] } }""",
            AwardWindow.Starting(Today), 1, Today, Recorded.Gazetteer);
        notice.Should().Throw<SourceFetchException>().Which.Message.Should().Be("NSF Awards answered E: bad \uFFFD");
    }

    [Fact]
    public void ClinicalTrials_SkipsMalformedNctNumbers()
    {
        var page = ClinicalTrialsAdapter.Parse(Studies(Study("NCT123"), Study("NCT1234567A"),
            Study("NCT123456789"), Study("nct00000001")), Sweep, Today);

        page.Drafts.Select(d => d.NativeId).Should().Equal("NCT00000001");
        page.Skipped.Should().Be(3);
    }

    /// <summary>Wave-2 review F3: a study dated 9999 moved the ctgov cursor to 9999-12-30, which then found nothing, forever.</summary>
    [Fact]
    public void FutureDates_AreSkipped_AndNoCursorPassesToday()
    {
        var page = ClinicalTrialsAdapter.Parse(Studies(Study("NCT00000001", firstPosted: "9999-12-31", lastUpdate: "9999-12-31"),
            Study("NCT00000002", lastUpdate: "9999-12-31"), Study("NCT00000003"), Study("NCT00000004", title: "")), Sweep, Today);

        page.Drafts.Select(d => d.Id).Should().Equal("ctg-nct00000002", "ctg-nct00000003");
        page.Skipped.Should().Be(2, "one study is dated ahead and one has no title");
        ClinicalTrialsAdapter.Cursor.Read(page.Next!)!.Since.Should().Be(new DateOnly(2026, 12, 1), "the newest real update less a day");
        var poisoned = new ClinicalTrialsAdapter.Cursor(new(9999, 12, 30), new(2026, 9, 1), "token", new(9999, 12, 31));
        poisoned.Within(Today).Should().Be(new ClinicalTrialsAdapter.Cursor(Today, new(2026, 9, 1), "token", null), "a stored bad cursor recovers");
        ClinicalTrialsAdapter.Cursor.Read(ClinicalTrialsAdapter.Parse(Studies(), poisoned, Today).Next!)!.Since.Should().Be(Today);

        var window = AwardWindow.Starting(new(2026, 9, 8));
        var nih = NihReporterAdapter.Parse(Recorded.Read("nih-page.json"), window, Today, Recorded.Gazetteer);
        var nihAhead = NihReporterAdapter.Parse(Recorded.Read("nih-page.json").Replace("\"2026-11-09T00:00:00\"", "\"2099-11-09T00:00:00\""),
            window, Today, Recorded.Gazetteer);
        nihAhead.Drafts.Should().HaveCount(nih.Drafts.Count - 1).And.OnlyContain(d => d.EventDate <= Today);
        nihAhead.Skipped.Should().Be(nih.Skipped + 1);
        var nsfAhead = NsfAwardsAdapter.Parse(Recorded.Read("nsf-page.json").Replace("\"10/14/2026\"", "\"10/14/2099\""), window, 1, Today,
            Recorded.Gazetteer);
        nsfAhead.Drafts.Should().NotContain(d => d.Id == "nsf-2701488").And.OnlyContain(d => d.EventDate <= Today);
        nsfAhead.Skipped.Should().Be(1);
        AwardWindow.Starting(new(9999, 1, 1)).Within(Today).Should().Be(AwardWindow.Starting(Today));
    }

    [Fact]
    public void ClinicalTrials_RefusesAPageTokenTooLongToSendBack()
    {
        var parse = () => ClinicalTrialsAdapter.Parse($$"""{ "studies": [], "nextPageToken": "{{new string('a', ClinicalTrialsAdapter.MaxTokenLength + 1)}}" }""",
            Sweep, Today);

        parse.Should().Throw<SourceFetchException>().Which.Should().BeEquivalentTo(new { Code = "invalid-response" });
        ClinicalTrialsAdapter.Parse($$"""{ "studies": [], "nextPageToken": "{{new string('a', 3000)}}" }""", Sweep, Today).Next!.Value!
            .Should().Contain(new string('a', 3000));
    }
}
