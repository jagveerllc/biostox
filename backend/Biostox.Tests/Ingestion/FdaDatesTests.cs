using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Ingestion;

/// <summary>
/// The two sources of FDA dates: decision dates in company filings, against answers shaped like EDGAR's full-text search,
/// and advisory committee meetings, against the Federal Register's notices of a year (<c>fda-meetings.json</c>, 2026-12-22).
/// </summary>
public class FdaDatesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 22);
    private const string Agent = "Example Labs admin@example.org";
    private const string Cik = "0001000001";

    private sealed class World(params KnownDecision[] known) : IFilerDirectory, IDecisionDirectory
    {
        public Task<IReadOnlyList<Filer>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Filer>>([new Filer(Cik, "Acme Bio, Inc.")]);

        public Task<CompanyDecisions> ForAsync(string cik, CancellationToken cancellationToken) =>
            Task.FromResult(new CompanyDecisions(
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["veltorimab"] = "Veltorimab", ["dorexafen"] = "Dorexafen" }, known));
    }

    private sealed record Filing(string Date, string Text, string Number = "000001", string File = "ex991.htm", string Cik = Cik, string Form = "8-K");

    private static async Task<(SourcePage Page, FakeHttpMessageHandler Handler)> ReadAsync(World world, SourceCursor cursor, params Filing[] filings)
    {
        var search = JsonSerializer.Serialize(new
        {
            hits = new
            {
                total = new { value = filings.Length },
                hits = filings.Select(f => new
                {
                    _id = $"0001000001-26-{f.Number}:{f.File}", _source = new { ciks = new[] { f.Cik }, file_date = f.Date, form = f.Form, adsh = $"0001000001-26-{f.Number}" }
                })
            }
        });
        var (client, handler) = Recorded.Client(request =>
        {
            if (request.RequestUri!.Host == "efts.sec.gov")
                return Recorded.Ok(search);
            var filing = filings.FirstOrDefault(f => request.RequestUri.AbsolutePath == $"/Archives/edgar/data/1000001/000100000126{f.Number}/{f.File}");
            return filing is { Text.Length: > 0 } ? Recorded.Ok($"<html><body><p>{filing.Text}</p></body></html>", "text/html") : Recorded.Status(HttpStatusCode.NotFound);
        });
        var options = Recorded.Options(o => o.Sources.Sec.UserAgent = Agent);
        return (await new DecisionDatesAdapter(client, options, new TestClock(Now), world, world).FetchAsync(cursor, default), handler);
    }

    private static SourceCursor Week => AwardWindow.Starting(Today.AddDays(-6), DecisionDatesAdapter.WindowDays).ToCursor();

    [Fact]
    public async Task A_filing_that_states_a_target_date_makes_one_record_with_the_sentence()
    {
        const string sentence = "The FDA accepted the BLA for veltorimab and set a PDUFA date of June 14, 2027.";
        var (page, handler) = await ReadAsync(new World(), Week, new Filing("2026-12-18", "Acme Bio reports news. " + sentence + " A call follows."));

        page.Should().BeEquivalentTo(new { Done = true, Skipped = 0 });
        var draft = page.Drafts.Should().ContainSingle().Subject;
        draft.Should().BeEquivalentTo(new
        {
            Id = "fda-decision-0001000001-2027-06-14", Kind = DevelopmentKind.FdaDate, Title = "FDA decision on Veltorimab (Acme Bio, Inc.)",
            Url = "https://www.sec.gov/Archives/edgar/data/1000001/000100000126000001/ex991.htm", SourceKey = "sec", EventDate = new DateOnly(2026, 12, 18)
        });
        draft.Evidence.Text.Should().Be(sentence);
        draft.Subjects.Should().Equal(new DraftSubject(SubjectKind.Organization, "Acme Bio, Inc.", "Filer"), new DraftSubject(SubjectKind.Intervention, "Veltorimab", "Drug"));
        Facts(draft, DevelopmentFacts.DueDate, DevelopmentFacts.FdaEvent, DevelopmentFacts.Status, DevelopmentFacts.Drug, DevelopmentFacts.Cik)
            .Should().Equal("2027-06-14", "DECISION", "EXPECTED", "Veltorimab", Cik);

        var search = handler.Requests[0].RequestUri!;
        search.Query.Should().Contain("forms=8-K,6-K&dateRange=custom&startdt=2026-12-16&enddt=2026-12-22&from=0");
        handler.Requests.Should().HaveCount(2).And.OnlyContain(r => r.Headers.UserAgent.ToString() == Agent);
        AwardWindow.Read(page.Next!).Should().Be(new AwardWindow(Today.AddDays(-3), 7, 0, 0), "the next run looks a few days back");
    }

    [Fact]
    public async Task Filings_are_read_in_order_so_a_moved_date_changes_the_record_of_the_first()
    {
        var (page, _) = await ReadAsync(new World(), Week,
            new Filing("2026-12-21", "The FDA extended the PDUFA date for veltorimab from March 15, 2027 to June 15, 2027.", "000002"),
            new Filing("2026-12-17", "The PDUFA date for veltorimab is March 15, 2027."));

        var draft = page.Drafts.Should().ContainSingle().Subject;
        draft.Id.Should().Be("fda-decision-0001000001-2027-03-15");
        Facts(draft, DevelopmentFacts.DueDate, DevelopmentFacts.FilingDate).Should().Equal("2027-06-15", "2026-12-21");
    }

    [Fact]
    public async Task Only_documents_of_known_companies_are_fetched_and_a_missing_one_is_skipped()
    {
        var (page, handler) = await ReadAsync(new World(), Week,
            new Filing("2026-12-17", "The PDUFA date is March 15, 2027.", Cik: "0000000009"),
            new Filing("2026-12-17", "The PDUFA date is March 15, 2027.", "000002", "../../x.htm"),
            new Filing("2026-12-17", "The PDUFA date is March 15, 2027.", "000003", "scan.pdf"),
            new Filing("2026-12-17", "The PDUFA date is March 15, 2027.", "000004", Form: "S-1"),
            new Filing("2026-12-17", "", "000005"));

        page.Should().BeEquivalentTo(new { Done = true, Skipped = 1 });
        page.Drafts.Should().BeEmpty();
        handler.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_document_that_takes_too_long_to_read_is_skipped_and_the_others_are_read()
    {
        var (page, _) = await ReadAsync(new World(), Week,
            new Filing("2026-12-17", string.Concat(Enumerable.Repeat("<!--", 1_000_000))),
            new Filing("2026-12-18", "The PDUFA date for veltorimab is March 15, 2027.", "000002"));

        page.Should().BeEquivalentTo(new { Done = true, Skipped = 1 });
        page.Drafts.Should().ContainSingle().Which.Id.Should().Be("fda-decision-0001000001-2027-03-15");
    }

    [Fact]
    public async Task A_first_run_starts_eleven_months_back_and_goes_on_week_by_week()
    {
        var (page, handler) = await ReadAsync(new World(), SourceCursor.Start);

        handler.Requests.Single().RequestUri!.Query.Should().Contain("startdt=2026-01-26&enddt=2026-02-01");
        page.Done.Should().BeFalse();
        AwardWindow.Read(page.Next!).Should().Be(new AwardWindow(new(2026, 2, 2), 7, 0, 0));
    }

    private static readonly KnownDecision March = new($"{Cik}-2027-03-15", new(2027, 3, 15), "Veltorimab", new(2026, 11, 1), Decided: false);

    private static KnownDecision? Merge(KnownDecision[] known, DecisionDateText.Mention mention, string filed = "2026-12-20") =>
        DecisionDatesAdapter.Merge(known.ToList(), Cik, mention, DateOnly.Parse(filed, System.Globalization.CultureInfo.InvariantCulture));

    private static DecisionDateText.Mention Says(int month, string? drug = "Veltorimab", bool moved = false, DateOnly? before = null, bool decided = false) =>
        new(new DateOnly(2027, month, 15), drug, "…", moved, before, decided);

    [Fact]
    public void A_repeated_date_changes_nothing_and_a_new_fact_does()
    {
        Merge([March], Says(3)).Should().BeNull();
        Merge([March], Says(3, drug: null)).Should().BeNull("the company's only decision that day");
        Merge([March with { Drug = null }], Says(3)).Should().Be(March with { Filed = new(2026, 12, 20) }, "now the drug is known");
        Merge([March], Says(3, decided: true)).Should().Be(March with { Filed = new(2026, 12, 20), Decided = true });
        Merge([March], Says(3, decided: true), "2026-10-01").Should().BeNull("an older filing never changes what a newer one said");
        Merge([], Says(3, decided: true)).Should().BeNull("nothing is left to wait for");
    }

    [Fact]
    public void A_moved_date_changes_the_decision_it_was_and_no_other()
    {
        var other = new KnownDecision($"{Cik}-2027-05-01", new(2027, 5, 1), "Dorexafen", new(2026, 11, 1), Decided: false);

        Merge([March, other], Says(6, moved: true)).Should().Be(March with { Due = new(2027, 6, 15), Filed = new(2026, 12, 20) });
        Merge([March, other], Says(6, drug: null, moved: true, before: March.Due))!.NativeId.Should().Be(March.NativeId);
        Merge([March, other], Says(6, drug: null, moved: true))!.NativeId.Should().Be($"{Cik}-2027-06-15", "it could be either");
        Merge([March], Says(6))!.NativeId.Should().Be($"{Cik}-2027-06-15", "a second application for the same drug");
        Merge([March], Says(3, "Dorexafen"))!.NativeId.Should().Be($"{Cik}-2027-03-15-dorexafen", "two drugs on one day");
    }

    [Fact]
    public void The_meetings_of_a_year_come_from_its_notices()
    {
        var drafts = FdaMeetingsAdapter.Parse(Recorded.Read("fda-meetings.json"), Today, out var skipped);

        skipped.Should().Be(0);
        drafts.Should().HaveCount(14).And.OnlyContain(d => d.Kind == DevelopmentKind.FdaDate && d.SourceKey == "fda-meetings");
        drafts.Select(d => d.Title).Should().NotContain(t => t.Contains("Tobacco") || t.Contains("Renewal") || t.Contains("Nominations") || t.Contains("Docket"));

        var next = drafts.Single(d => d.Id == "fda-meeting-2026-25515");
        next.Should().BeEquivalentTo(new
        {
            Title = "Peripheral and Central Nervous System Drugs Advisory Committee: New Drug Application 210862 for Troriluzole Oral Capsules",
            Summary = "The FDA's Peripheral and Central Nervous System Drugs Advisory Committee meets on 2027-02-08 about New Drug Application 210862 for Troriluzole Oral Capsules.",
            EventDate = new DateOnly(2026, 12, 15)
        });
        Facts(next, DevelopmentFacts.DueDate, DevelopmentFacts.FdaEvent, DevelopmentFacts.Status, DevelopmentFacts.Docket)
            .Should().Equal("2027-02-08", "ADVISORY_COMMITTEE", "EXPECTED", "FDA-2026-N-15118");

        drafts.Single(d => d.Id == "fda-meeting-2026-26039").Subjects.Should().Equal(new DraftSubject(SubjectKind.Organization, "Whiterabbit.ai", "Applicant"));
        drafts.Single(d => d.Id == "fda-meeting-2026-15149").Title.Should().Be("Pediatric Advisory Committee meeting");
    }

    /// <summary>Text made to be slow. Every search has a time limit, so one that isn't linear throws.</summary>
    [Fact]
    public void Text_made_to_be_slow_is_read_like_any_other()
    {
        static string Many(string text) => string.Concat(Enumerable.Repeat(text, 100_000 / text.Length));
        static object Notice(string number, string title) => new
        {
            document_number = number, title, html_url = "https://www.federalregister.gov/d/" + number, publication_date = "2026-12-01",
            dates = "The meeting will be held on March 3, 2027. " + Many("March 3, "), docket_ids = new[] { "FDA-2026-N-0001" }
        };
        var body = JsonSerializer.Serialize(new
        {
            count = 3,
            results = new[]
            {
                Notice("2026-1", Many("Advisory Committee ") + "; " + Many("Notice of ")),
                Notice("2026-2", "The Pediatric Advisory Committee (PAC); Notice of Meeting; Request From " + Many("9 ") + "Acme Bio" + Many(" ") + " for Tablets"),
                Notice("2026-3", "Oncologic Drugs Advisory Committee; Notice of Meeting; " + Many("From 9 "))
            }
        });

        var drafts = FdaMeetingsAdapter.Parse(body, Today, out var skipped);

        skipped.Should().Be(0);
        drafts.Select(d => d.Id).Should().Equal("fda-meeting-2026-2", "fda-meeting-2026-3");
        drafts[0].Title.Should().StartWith("Pediatric Advisory Committee: Request From 9 9");
        drafts[0].Subjects.Should().ContainSingle().Which.Label.Should().EndWith("9 Acme Bio");

        DecisionDateText.Find("PDUFA March 1, 2027 approved " + Many("approved ahead of ") + "a day", Today, new Dictionary<string, string>())
            .Should().ContainSingle().Which.Decided.Should().BeFalse();
        DecisionDateText.Sentences(Many("Inc. ")).Should().ContainSingle();
        StoredDecisions.DrugNames([new JsonObject { [DevelopmentFacts.Interventions] = new JsonArray("Dorexafen" + Many(" ") + "80 mg") }])
            .Keys.Should().Equal("Dorexafen");
    }

    [Fact]
    public void An_amended_date_changes_the_meeting_and_says_so_when_the_notice_doesn_t_give_the_new_one()
    {
        var drafts = FdaMeetingsAdapter.Parse(Recorded.Read("fda-meetings.json"), Today, out _);

        var changed = drafts.Single(d => d.Id == "fda-meeting-2026-13096");
        changed.Url.Should().Contain("2026-15016", "the amendment has the new date");
        changed.Summary.Should().StartWith("The FDA changed the date of the Cellular, Tissue, and Gene Therapies Advisory Committee's meeting about Biologics License Application (BLA) 125842")
            .And.EndWith("which was to be on 2026-07-29. The notice has the new date.");
        changed.Subjects.Should().Equal(new DraftSubject(SubjectKind.Organization, "Capricor, Inc.", "Applicant"));
        Facts(changed, DevelopmentFacts.DueDate, DevelopmentFacts.Status).Should().Equal("2026-07-29", "DATE_CHANGED");
        drafts.Should().NotContain(d => d.Id == "fda-meeting-2026-15016" || d.Id == "fda-meeting-2026-15017");
    }

    [Fact]
    public async Task The_notices_are_asked_for_in_one_request()
    {
        var (client, handler) = Recorded.Client(_ => Recorded.Ok("""{"count":0}"""));

        var page = await new FdaMeetingsAdapter(client, Recorded.Options(), new TestClock(Now)).FetchAsync(SourceCursor.Start, default);

        page.Should().BeEquivalentTo(new { Done = true, Skipped = 0 });
        var asked = Uri.UnescapeDataString(handler.Requests.Single().RequestUri!.ToString());
        asked.Should().StartWith("https://www.federalregister.gov/api/v1/documents.json?")
            .And.Contain("conditions[publication_date][gte]=2025-12-22").And.Contain("conditions[term]=\"advisory committee\" meeting");
    }

    [Fact]
    public void Names_come_from_the_studies_without_doses_and_general_words()
    {
        JsonObject Study(string json) => JsonNode.Parse(json)!.AsObject();

        var names = StoredDecisions.DrugNames(
        [
            Study("""{"interventions":["Veltorimab 80 mg","Placebo","Standard of care","Dorexafen + Pembrolizumab"],"otherNames":{"Veltorimab 80 mg":["ACM-101","IV","Acme's drug"],"Placebo":["Saline"]}}"""),
            Study("""{"interventions":["Matching placebo tablet"]}"""), Study("{}")
        ]);

        names.Should().Equal(new Dictionary<string, string> { ["Veltorimab"] = "Veltorimab", ["ACM-101"] = "Veltorimab", ["Dorexafen"] = "Dorexafen" });
    }

    private static IEnumerable<string?> Facts(DevelopmentDraft draft, params string[] names) => names.Select(n => draft.Facts[n]?.ToString());
}
