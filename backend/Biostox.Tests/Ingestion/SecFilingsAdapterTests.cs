using System.Net;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Biostox.Tests.Ingestion;

/// <summary>
/// SEC EDGAR's submissions API against recorded live responses (<c>sec-abbvie.json</c>, <c>sec-novo-nordisk.json</c>,
/// recorded 2026-12-10 by <c>scripts/discovery/record-source-fixtures.py --only sec</c>).
/// </summary>
public class SecFilingsAdapterTests
{
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = DateOnly.FromDateTime(RecordedAt.UtcDateTime);
    private const string Agent = "Example Labs admin@example.org";

    private static readonly Filer AbbVie = new("0001551152", "AbbVie Inc.");
    private static readonly Filer Novo = new("0000353278", "Novo Nordisk A/S");

    private sealed class Filers(params Filer[] filers) : IFilerDirectory
    {
        public Task<IReadOnlyList<Filer>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Filer>>(filers.OrderBy(f => f.Cik, StringComparer.Ordinal).ToList());
    }

    private static IOptions<IngestionOptions> Options() =>
        Recorded.Options(o =>
        {
            o.Sources.Sec.UserAgent = Agent;
        });

    private static (SecFilingsAdapter Adapter, FakeHttpMessageHandler Handler) Adapter(IFilerDirectory filers,
        Func<HttpRequestMessage, HttpResponseMessage>? respond = null)
    {
        var (client, handler) = Recorded.Client(respond ?? (request => Recorded.Ok(Recorded.Read(
            request.RequestUri!.AbsolutePath.EndsWith("CIK0000353278.json", StringComparison.Ordinal) ? "sec-novo-nordisk.json" : "sec-abbvie.json"))));
        return (new SecFilingsAdapter(client, Options(), new TestClock(RecordedAt), filers), handler);
    }

    [Fact]
    public async Task ACompanysPage_KeepsItsCurrentQuarterlyAndAnnualReports_FiledInTheWindow_NamingTheOperator()
    {
        var (adapter, handler) = Adapter(new Filers(AbbVie));

        var page = await adapter.FetchAsync(SourceCursor.Start, default);

        var request = handler.Requests.Single();
        request.RequestUri!.ToString().Should().Be("https://data.sec.gov/submissions/CIK0001551152.json");
        request.Headers.UserAgent.ToString().Should().Be(Agent);
        page.Drafts.Select(d => (string)d.Facts[DevelopmentFacts.Form]!).Should().Equal("10-Q", "8-K", "8-K", "8-K", "8-K");
        page.Drafts.Should().OnlyContain(d => d.EventDate >= Today.AddDays(-90),
            "the 8-Ks of September and August are older than the window, and Forms 3, 4 and 144 are left out");
        page.Should().BeEquivalentTo(new { Done = true, Skipped = 0 });
        page.Next.Should().Be(SourceCursor.Start, "one company is the whole sweep");

        var results = page.Drafts.Single(d => d.Id == "sec-0001551152-26-000033");
        results.Should().BeEquivalentTo(new
        {
            Kind = DevelopmentKind.Filing, Title = "AbbVie Inc. 8-K: Results of operations",
            Url = "https://www.sec.gov/Archives/edgar/data/1551152/000155115226000033/abbv-20261030.htm",
            Publisher = "U.S. Securities and Exchange Commission", SourceKey = "sec", NativeId = "0001551152-26-000033",
            EventDate = new DateOnly(2026, 10, 30), Places = Array.Empty<DraftPlace>()
        });
        results.Summary.Should().Be("EDGAR lists a Form 8-K filed by AbbVie Inc. (CIK 0001551152) on 2026-10-30 for an event on 2026-10-30, " +
                                    "reporting item 2.02 (results of operations) and item 9.01 (financial statements and exhibits). " +
                                    "The filing, not this record, says what the company reported.");
        results.Facts.ToJsonString().Should().Be(
            """{"form":"8-K","accessionNumber":"0001551152-26-000033","filingDate":"2026-10-30","reportDate":"2026-10-30",""" +
            """ "items":["Results of operations","Financial statements and exhibits"],"itemCodes":["2.02","9.01"],"cik":"0001551152",""".TrimStart() +
            """ "filer":"AbbVie Inc.","sic":"2834","industry":"Pharmaceutical Preparations"}""".TrimStart());
        results.Subjects.Should().Equal(new DraftSubject(SubjectKind.Organization, "AbbVie Inc.", "Filer"));
        results.Evidence.Kind.Should().Be("EditorialSummary");
        results.License.Should().Contain("copies none of the filing's text");

        page.Drafts.Single(d => d.Id == "sec-0001551152-26-000037").Should().BeEquivalentTo(new
        {
            Title = "AbbVie Inc. 10-Q: Quarterly report for the period ended 2026-09-30",
            Url = "https://www.sec.gov/Archives/edgar/data/1551152/000155115226000037/abbv-20260930.htm"
        });
        page.Drafts.Where(d => (string)d.Facts[DevelopmentFacts.Form]! == "8-K").Select(d => d.Title).Should().Equal(
            "AbbVie Inc. 8-K: Director or officer change", "AbbVie Inc. 8-K: Results of operations",
            "AbbVie Inc. 8-K: Director or officer change", "AbbVie Inc. 8-K: Results of operations");
    }

    [Fact]
    public void AForeignIssuersReports_Are6Ks_NamedAfterTheIssuerList_WithEdgarsNameAsTheFiler()
    {
        var drafts = SecFilingsAdapter.Parse(Recorded.Read("sec-novo-nordisk.json"), Novo, new(2026, 11, 10), new(2026, 12, 10)).Drafts;

        drafts.Should().HaveCount(5, "five 6-Ks were filed in the 30 days to 2026-12-10");
        var report = drafts[0];
        report.Should().BeEquivalentTo(new
        {
            Id = "sec-0001171843-26-007931", Title = "Novo Nordisk A/S 6-K: Report of a foreign private issuer",
            EventDate = new DateOnly(2026, 12, 7)
        });
        report.Summary.Should().StartWith("EDGAR lists a Form 6-K filed by Novo Nordisk A/S (CIK 0000353278) on 2026-12-07 for an event on 2026-12-07.");
        report.Facts[DevelopmentFacts.Filer]!.GetValue<string>().Should().Be("NOVO NORDISK A S");
        report.Facts.ContainsKey(DevelopmentFacts.Items).Should().BeFalse();
        report.Subjects.Should().Equal(new DraftSubject(SubjectKind.Organization, "NOVO NORDISK A S", "Filer"));
    }

    [Fact]
    public async Task ASweep_ReadsOneCompanyAPage_InCikOrder_AndEndsWithTheLast()
    {
        var (adapter, handler) = Adapter(new Filers(AbbVie, Novo));

        var first = await adapter.FetchAsync(SourceCursor.Start, default);
        var second = await adapter.FetchAsync(first.Next!, default);

        handler.Requests.Select(r => r.RequestUri!.AbsolutePath).Should().Equal(
            "/submissions/CIK0000353278.json", "/submissions/CIK0001551152.json");
        first.Should().BeEquivalentTo(new { Done = false });
        first.Drafts.Should().OnlyContain(d => d.Facts[DevelopmentFacts.Cik]!.GetValue<string>() == Novo.Cik);
        second.Should().BeEquivalentTo(new { Done = true });
        second.Next.Should().Be(SourceCursor.Start);
        second.Drafts.Should().OnlyContain(d => d.Facts[DevelopmentFacts.Cik]!.GetValue<string>() == AbbVie.Cik);
    }

    [Fact]
    public async Task ACompanyLeavingTheList_DoesntStopTheSweep_AndWithNoFilersThereIsNothingToRead()
    {
        var (adapter, handler) = Adapter(new Filers(Novo));

        var past = await adapter.FetchAsync(SecFilingsAdapter.ToCursor(AbbVie.Cik), default);
        past.Should().BeEquivalentTo(new { Done = true, Drafts = Array.Empty<DevelopmentDraft>() }, "the cursor is past the last filer");
        handler.Requests.Should().BeEmpty();

        var (empty, emptyHandler) = Adapter(new Filers());
        (await empty.FetchAsync(SourceCursor.Start, default)).Should().BeEquivalentTo(new { Done = true, Drafts = Array.Empty<DevelopmentDraft>() });
        emptyHandler.Requests.Should().BeEmpty();

        var resumed = await adapter.FetchAsync(new SourceCursor("not json"), default);
        resumed.Drafts.Should().NotBeEmpty("an unreadable cursor starts the sweep over");
    }

    [Fact]
    public async Task ACikEdgarDoesntKnow_IsPassedOver_ButAnAnswerForAnotherCompanyFailsTheRun()
    {
        var unknown = new Filer("0000000001", "Nobody Inc.");
        var (adapter, _) = Adapter(new Filers(unknown, AbbVie), respond: request =>
            request.RequestUri!.AbsolutePath.Contains("CIK0000000001", StringComparison.Ordinal)
                ? Recorded.Status(HttpStatusCode.NotFound, "<Error><Code>NoSuchKey</Code></Error>")
                : Recorded.Ok(Recorded.Read("sec-abbvie.json")));

        var page = await adapter.FetchAsync(SourceCursor.Start, default);
        page.Should().BeEquivalentTo(new { Done = false, Drafts = Array.Empty<DevelopmentDraft>() });
        (await adapter.FetchAsync(page.Next!, default)).Drafts.Should().NotBeEmpty();

        var (mixedUp, _) = Adapter(new Filers(Novo), respond: _ => Recorded.Ok(Recorded.Read("sec-abbvie.json")));
        var wrong = () => mixedUp.FetchAsync(SourceCursor.Start, default);
        (await wrong.Should().ThrowAsync<SourceFetchException>()).Which.Code.Should().Be("invalid-response");

        var (refused, _) = Adapter(new Filers(AbbVie), respond: _ => Recorded.Status(HttpStatusCode.Forbidden, "Undeclared Automated Tool"));
        var forbidden = () => refused.FetchAsync(SourceCursor.Start, default);
        (await forbidden.Should().ThrowAsync<SourceFetchException>()).Which.Code.Should().Be("http-403");
    }

    [Theory]
    [InlineData("8-K/A", "2.02,9.01", null, "Acme Bio Inc. 8-K/A: Results of operations (amendment)")]
    [InlineData("8-K", "9.01", null, "Acme Bio Inc. 8-K: Financial statements and exhibits")]
    [InlineData("8-K", "", null, "Acme Bio Inc. 8-K: Current report")]
    [InlineData("8-K", "1.01,2.03,7.01,9.01", null, "Acme Bio Inc. 8-K: Material definitive agreement, New financial obligation, Regulation FD disclosure")]
    [InlineData("8-K", "1.01,10.99", null, "Acme Bio Inc. 8-K: Material definitive agreement, Item 10.99")]
    [InlineData("10-K", "", "2025-12-31", "Acme Bio Inc. 10-K: Annual report for the period ended 2025-12-31")]
    [InlineData("20-F/A", "", null, "Acme Bio Inc. 20-F/A: Annual report (amendment)")]
    [InlineData("10-Q", "", null, "Acme Bio Inc. 10-Q: Quarterly report")]
    public void Titles_NameTheCompanyTheFormAndWhatItReports(string form, string items, string? reportDate, string title) =>
        SecFilingsAdapter.Title("Acme Bio Inc.", form, SecFilingsAdapter.ItemCodes(items), reportDate is null ? null : DateOnly.Parse(reportDate))
            .Should().Be(title);

    [Fact]
    public void Links_GoToThePrimaryDocument_OrTheFilingsIndexWhenItIsntAPlainPath()
    {
        SecFilingsAdapter.DocumentUrl("0000078003", "0000078003-26-000101", "pfe-20260930.htm")
            .Should().Be("https://www.sec.gov/Archives/edgar/data/78003/000007800326000101/pfe-20260930.htm");
        foreach (var odd in new[] { null, "", "../../x.htm", "https://evil.example/x", "a b.htm", "/abs.htm" })
            SecFilingsAdapter.DocumentUrl("0000078003", "0000078003-26-000101", odd)
                .Should().Be("https://www.sec.gov/Archives/edgar/data/78003/000007800326000101/0000078003-26-000101-index.htm");
        SecFilingsAdapter.Cik("78003").Should().Be("0000078003");
        SecFilingsAdapter.Cik("12345678901").Should().BeNull();
        SecFilingsAdapter.Cik("CIK78003").Should().BeNull();
    }

    [Fact]
    public void RecordedFilings_SurviveTheWritersChecks_AndClassifyByTheFilersIndustry()
    {
        var (drafts, skipped) = SecFilingsAdapter.Parse(Recorded.Read("sec-abbvie.json"), AbbVie, Today.AddDays(-365), Today);

        skipped.Should().Be(0);
        drafts.Where(d => Biostox.Infrastructure.Intelligence.DevelopmentRows.Normalize(new ClassifiedDraft(d, DevelopmentClassification.None)) is null)
            .Should().BeEmpty();
        var classifier = new RuleClassifier();
        drafts.Select(d => classifier.Classify(ClassificationInput.From(d))).Should().OnlyContain(r => !r.Excluded && r.Classification.Domains.Contains("biopharma"));

        ClassificationInput Filing(string title, string? sic) =>
            new(ExploreSources.SecKey, DevelopmentKind.Filing, "0000000001-26-000001", title, [], [], [], [], null, sic);
        classifier.Classify(Filing("Acme Dx Inc. 8-K: Results of operations", "2835")).Classification.Domains.Should().Equal("diagnostics");
        classifier.Classify(Filing("Acme Instruments Inc. 10-Q: Quarterly report", "3826")).Classification.Domains.Should().Equal("tools");
        classifier.Classify(Filing("Acme Inc. 10-Q: Quarterly report", null)).Classification.Domains.Should().Equal("biopharma");
        var crispr = classifier.Classify(Filing("CRISPR Therapeutics AG 8-K: Other events", "2836"));
        crispr.Classification.Associations.Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Role = RuleClassifier.FilingRole, Locator = "EDGAR submissions: the issuer's name, form and 8-K items"
        });
        ClassificationInput.From(drafts[0]).Sic.Should().Be("2834", "a stored filing reclassifies from its facts");
    }
}
