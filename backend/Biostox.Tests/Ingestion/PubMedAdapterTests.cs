using System.Text.Json;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Infrastructure.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Ingestion;

/// <summary>
/// PubMed's E-utilities against recorded live responses (<c>pubmed-esearch.json</c>, <c>pubmed-efetch-1.xml</c> and
/// <c>-2.xml</c>, recorded 2026-12-10 by <c>scripts/discovery/record-source-fixtures.py --only pubmed</c>) for three
/// studies: BNT162b2's pivotal trial (NCT04368728), mRNA-1273's (NCT04470427) and a new registration with no articles.
/// </summary>
public class PubMedAdapterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private static readonly StoredStudy Pfizer = new("ctg-nct04368728", "NCT04368728");
    private static readonly StoredStudy Moderna = new("ctg-nct04470427", "NCT04470427");
    private static readonly StoredStudy Fresh = new("ctg-nct07911553", "NCT07911553");

    private sealed class Studies(params StoredStudy[] studies) : IStudyDirectory
    {
        public List<string?> Asked { get; } = [];

        public Task<IReadOnlyList<StoredStudy>> NextAsync(string? after, int take, CancellationToken cancellationToken)
        {
            Asked.Add(after);
            return Task.FromResult<IReadOnlyList<StoredStudy>>(studies.OrderBy(s => s.DevelopmentId, StringComparer.Ordinal)
                .Where(s => after is null || string.CompareOrdinal(s.DevelopmentId, after) > 0).Take(take).ToList());
        }
    }

    private static readonly Dictionary<string, string> ByNct = new()
    {
        [Pfizer.Nct] = Pfizer.DevelopmentId, [Moderna.Nct] = Moderna.DevelopmentId, [Fresh.Nct] = Fresh.DevelopmentId
    };

    private static HttpResponseMessage Recordings(HttpRequestMessage request)
    {
        var url = request.RequestUri!.AbsoluteUri;
        if (url.Contains("/esearch.fcgi", StringComparison.Ordinal))
            return Recorded.Ok(Recorded.Read("pubmed-esearch.json"));
        // The recording fetched the found PMIDs in two chunks, 25 then 8, in the search's order.
        return Recorded.Ok(Recorded.Read(url.Contains("id=34525277", StringComparison.Ordinal) ? "pubmed-efetch-2.xml" : "pubmed-efetch-1.xml"),
            "text/xml");
    }

    private static (PubMedAdapter Adapter, FakeHttpMessageHandler Handler) Adapter(IStudyDirectory studies, string email = "",
        Func<HttpRequestMessage, HttpResponseMessage>? respond = null)
    {
        var (client, handler) = Recorded.Client(respond ?? Recordings);
        var options = Recorded.Options(o => o.Sources.PubMed.Email = email);
        return (new PubMedAdapter(client, options, new TestClock(Now), studies), handler);
    }

    [Fact]
    public async Task APage_SearchesItsStudiesNctNumbers_AndKeepsTheArticlesThatReportThem()
    {
        var (adapter, handler) = Adapter(new Studies(Pfizer, Moderna, Fresh), email: "ops@example.org");

        var page = await adapter.FetchAsync(SourceCursor.Start, default);

        handler.Requests.Should().HaveCount(3, "one search, then the 33 articles in chunks of 25");
        var search = handler.Requests[0].RequestUri!.AbsoluteUri;
        search.Should().StartWith("https://eutils.ncbi.nlm.nih.gov/entrez/eutils/esearch.fcgi?db=pubmed&retmode=json&retmax=1000&retstart=0&term=");
        Uri.UnescapeDataString(search).Should().Contain("term=NCT04368728[si] OR NCT04470427[si] OR NCT07911553[si]")
            .And.EndWith("&tool=biostox&email=ops@example.org");
        handler.Requests[1].RequestUri!.AbsoluteUri.Should()
            .Be("https://eutils.ncbi.nlm.nih.gov/entrez/eutils/efetch.fcgi?db=pubmed&retmode=xml&id=41622397,41369204,40838594,40396505,40237463," +
                "39836458,39679349,39261482,39225478,39209823,39197299,38012751,37385888,37330602,37075127,36202997,36055877,35792746," +
                "35785530,35739094,35535503,35472295,35145311,35131133,34551225&tool=biostox&email=ops%40example.org");
        handler.Requests[2].RequestUri!.AbsoluteUri.Should().Contain("id=34525277,34401888,34043894,33524990,33378609,33301246,33053279,32785213&");

        page.Drafts.Should().BeEmpty("PubMed adds to stored studies, never developments of its own");
        page.Should().BeEquivalentTo(new { Done = true, Skipped = 0 });
        var publications = page.Publications!.Publications;
        publications.Should().HaveCount(29, "28 articles, one of them reporting both trials");
        publications.Count(p => p.DevelopmentId == Pfizer.DevelopmentId).Should().Be(11);
        publications.Count(p => p.DevelopmentId == Moderna.DevelopmentId).Should().Be(18);
        publications.Should().NotContain(p => p.DevelopmentId == Fresh.DevelopmentId);
        publications.Select(p => p.Pmid).Should().NotContain(["40396505", "40237463", "39197299", "38012751", "34401888"],
            "systematic reviews, reviews and a preprint report no study's results");
        publications.Where(p => p.Pmid == "36055877").Select(p => p.DevelopmentId).Should().BeEquivalentTo([Pfizer.DevelopmentId, Moderna.DevelopmentId]);
        publications.Where(p => p.Pmid == "33524990").Select(p => p.DevelopmentId).Should().Equal([Pfizer.DevelopmentId],
            "the article's other trial, NCT04380701, isn't on the page");
        publications.Count(p => p.Pmid == "39209823").Should().Be(1, "PubMed lists the trial twice on that article");

        publications.Single(p => p.Pmid == "33378609").Should().Be(new StudyPublicationDraft(Moderna.DevelopmentId, "33378609",
            "Efficacy and Safety of the mRNA-1273 SARS-CoV-2 Vaccine.", "The New England journal of medicine", "2020-12-30",
            "10.1056/NEJMoa2035389"));
        publications.Single(p => p.Pmid == "41369204").PublishedOn.Should().Be("2025-12", "no electronic date: the issue's month");
        publications.Single(p => p.Pmid == "40838594").PublishedOn.Should().Be("2026-01-08");
        page.Publications.ChangesFrom.Should().BeNull("the first sweep has nothing to compare with");
    }

    [Fact]
    public async Task ASweep_WalksTheStudiesInPages_ThenRemembersWhenItBegan_SoTheNextSweepReportsNews()
    {
        var studies = Enumerable.Range(1, PubMedAdapter.StudiesPerPage + 1)
            .Select(i => new StoredStudy($"ctg-nct{i:00000000}", $"NCT{i:00000000}")).ToArray();
        var directory = new Studies(studies);
        var clock = new TestClock(Now);
        var (client, handler) = Recorded.Client(_ => Recorded.Ok("""{"esearchresult":{"count":"0","idlist":[]}}"""));
        var adapter = new PubMedAdapter(client, Recorded.Options(), clock, directory);

        var first = await adapter.FetchAsync(SourceCursor.Start, default);
        first.Done.Should().BeFalse();
        clock.Advance(TimeSpan.FromMinutes(5));
        var second = await adapter.FetchAsync(first.Next!, default);
        second.Done.Should().BeTrue();
        directory.Asked.Should().Equal(null, "ctg-nct00000100");
        handler.Requests.Should().HaveCount(2, "a search finding nothing fetches nothing");
        first.Publications!.ChangesFrom.Should().BeNull();
        second.Publications!.ChangesFrom.Should().BeNull();

        clock.Advance(TimeSpan.FromDays(1));
        var next = await adapter.FetchAsync(second.Next!, default);
        next.Publications!.ChangesFrom.Should().Be(Now, "the sweep that began then asked about every study stored before it");
        directory.Asked.Should().Equal(null, "ctg-nct00000100", null);
        using var cursor = JsonDocument.Parse(next.Next!.Value!);
        cursor.RootElement.GetProperty("started").GetDateTimeOffset().Should().Be(Now.AddDays(1).AddMinutes(5));
        cursor.RootElement.GetProperty("checked").GetDateTimeOffset().Should().Be(Now);
    }

    [Fact]
    public async Task NoStoredStudies_EndTheSweepWithoutARequest()
    {
        var (adapter, handler) = Adapter(new Studies());

        var page = await adapter.FetchAsync(new SourceCursor("not json"), default);

        page.Done.Should().BeTrue();
        page.Publications.Should().BeNull();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task ARefusedSearch_FailsTheRun()
    {
        var (adapter, _) = Adapter(new Studies(Pfizer), respond: _ => Recorded.Ok("""{"esearchresult":{"ERROR":"Invalid query"}}"""));

        var fetch = () => adapter.FetchAsync(SourceCursor.Start, default);

        (await fetch.Should().ThrowAsync<SourceFetchException>()).Which.Code.Should().Be("invalid-response");
    }

    [Theory]
    [InlineData("""{"esearchresult":{"count":"1","idlist":["invalid"]}}""")]
    [InlineData("""{"esearchresult":{"count":"2","idlist":["1","1"]}}""")]
    [InlineData("""{"esearchresult":{"count":"1","idlist":[]}}""")]
    [InlineData("""{"esearchresult":{"count":"2","idlist":["34525277"]}}""")]
    [InlineData("""{"esearchresult":{"count":"0","idlist":[],"retstart":"1000"}}""")]
    [InlineData("""{"esearchresult":{}}""")]
    public async Task IncompleteSearch_CannotMarkAStudyAsChecked(string body)
    {
        var (adapter, _) = Adapter(new Studies(Pfizer), respond: _ => Recorded.Ok(body));
        var fetch = () => adapter.FetchAsync(SourceCursor.Start, default);
        (await fetch.Should().ThrowAsync<SourceFetchException>()).Which.Code.Should().Be("invalid-response");
    }

    [Theory]
    [InlineData("Retracted Publication", PublicationWarning.Retraction)]
    [InlineData("Expression of Concern", PublicationWarning.ExpressionOfConcern)]
    public async Task IncompleteFetch_CannotAdvanceBeforeAnExplicitWarningIsRead(string type, PublicationWarning warning)
    {
        var first = true;
        var (adapter, _) = Adapter(new Studies(Pfizer), respond: request =>
        {
            if (request.RequestUri!.AbsoluteUri.Contains("esearch.fcgi", StringComparison.Ordinal))
                return Recorded.Ok("""{"esearchresult":{"count":"2","idlist":["11","12"]}}""");
            var article = $"<PubmedArticle><MedlineCitation><PMID>11</PMID><Article><ArticleTitle>Example</ArticleTitle>" +
                $"<PublicationTypeList><PublicationType>{type}</PublicationType></PublicationTypeList></Article></MedlineCitation></PubmedArticle>";
            var second = first ? "" : "<PubmedBookArticle><BookDocument><PMID>12</PMID></BookDocument></PubmedBookArticle>";
            first = false;
            return Recorded.Ok($"<PubmedArticleSet>{article}{second}</PubmedArticleSet>", "text/xml");
        });

        var fetch = () => adapter.FetchAsync(SourceCursor.Start, default);
        (await fetch.Should().ThrowAsync<SourceFetchException>()).Which.Code.Should().Be("invalid-response");
        var result = await fetch();
        result.Publications!.Alerts.Should().Equal(new PublicationAlert("11", warning));
        result.Publications.Publications.Should().BeEmpty();
        result.Publications.ChangesFrom.Should().BeNull();
        result.Skipped.Should().Be(0);
    }

    [Fact]
    public async Task AnArticlePubMedNeverReturns_IsSkippedAfterAFewTries()
    {
        var (adapter, _) = Adapter(new Studies(Pfizer), respond: request => request.RequestUri!.AbsoluteUri.Contains("esearch.fcgi", StringComparison.Ordinal)
            ? Recorded.Ok("""{"esearchresult":{"count":"2","idlist":["11","12"]}}""")
            : Recorded.Ok("<PubmedArticleSet><PubmedBookArticle><BookDocument><PMID>12</PMID></BookDocument></PubmedBookArticle></PubmedArticleSet>", "text/xml"));
        var fetch = () => adapter.FetchAsync(SourceCursor.Start, default);
        for (var i = 1; i < PubMedAdapter.MaxShortAnswers; i++)
            await fetch.Should().ThrowAsync<SourceFetchException>();
        var page = await fetch();
        page.Skipped.Should().Be(1);
        page.Next!.Value.Should().Contain(Pfizer.DevelopmentId, "the study is marked incomplete, so a later recovery isn't news");
    }

    [Fact]
    public async Task ManyArticles_AreReadInSearchPagesOfAThousand_UpToTheCap()
    {
        var requests = new List<string>();
        var (adapter, _) = Adapter(new Studies(Pfizer), respond: request =>
        {
            var url = request.RequestUri!.AbsoluteUri;
            requests.Add(url);
            if (url.Contains("/efetch.fcgi", StringComparison.Ordinal))
            {
                var books = url.Split("id=")[1].Split('&')[0].Split(',')
                    .Select(id => $"<PubmedBookArticle><BookDocument><PMID>{id}</PMID></BookDocument></PubmedBookArticle>");
                return Recorded.Ok($"<PubmedArticleSet>{string.Concat(books)}</PubmedArticleSet>", "text/xml");
            }
            var start = int.Parse(url.Split("retstart=")[1].Split('&')[0]);
            var ids = string.Join(',', Enumerable.Range(start + 1, 1000).Select(i => $"\"{i}\""));
            return Recorded.Ok("""{"esearchresult":{"count":"5000","idlist":[""" + ids + "]}}");
        });

        var capped = await adapter.FetchAsync(SourceCursor.Start, default);
        capped.Skipped.Should().Be(2000);

        requests.Count(r => r.Contains("/esearch.fcgi", StringComparison.Ordinal)).Should().Be(3);
        requests.Count(r => r.Contains("/efetch.fcgi", StringComparison.Ordinal)).Should().Be(PubMedAdapter.MaxArticlesPerPage / PubMedAdapter.ArticlesPerFetch);
    }

    [Theory]
    [InlineData("<html>not xml", "doesn't parse")]
    [InlineData("<eSearchResult/>", "without a set of articles")]
    public void AnswersThatArentArticleSets_AreRefused(string body, string reason)
    {
        var parse = () => PubMedAdapter.Parse(body, ByNct);

        parse.Should().Throw<SourceFetchException>().WithMessage($"*{reason}*");
    }

    [Fact]
    public void ArticleText_IsCleaned_DatesReadAsPreciselyAsGiven_AndUnreadableArticlesCounted()
    {
        const string body = """
            <?xml version="1.0" ?>
            <!DOCTYPE PubmedArticleSet PUBLIC "-//NLM//DTD PubMedArticle, 1st January 2025//EN" "https://dtd.nlm.nih.gov/ncbi/pubmed/out/pubmed_250101.dtd">
            <PubmedArticleSet>
            <PubmedArticle><MedlineCitation><PMID>101</PMID><Article><Journal><JournalIssue><PubDate><MedlineDate>2019 Nov-Dec</MedlineDate></PubDate></JournalIssue><Title>Journal
              of   tests</Title></Journal><ArticleTitle>Effect of <i>drug</i> on H<sub>2</sub>O
              intake</ArticleTitle><ELocationID EIdType="doi" ValidYN="N">10.1/bad</ELocationID><DataBankList><DataBank><DataBankName>ClinicalTrials.gov</DataBankName><AccessionNumberList><AccessionNumber>nct04368728</AccessionNumber></AccessionNumberList></DataBank></DataBankList><PublicationTypeList><PublicationType>Journal Article</PublicationType></PublicationTypeList></Article></MedlineCitation><PubmedData><ArticleIdList><ArticleId IdType="doi">10.2/good</ArticleId></ArticleIdList></PubmedData></PubmedArticle>
            <PubmedArticle><MedlineCitation><PMID>102</PMID><Article><Journal><JournalIssue><PubDate><Year>2020</Year><Month>Feb</Month><Day>30</Day></PubDate></JournalIssue></Journal><ArticleTitle></ArticleTitle><VernacularTitle>Wirkung</VernacularTitle><DataBankList><DataBank><DataBankName>ClinicalTrials.gov</DataBankName><AccessionNumberList><AccessionNumber>NCT04368728</AccessionNumber></AccessionNumberList></DataBank></DataBankList></Article></MedlineCitation></PubmedArticle>
            <PubmedArticle><MedlineCitation><PMID>0123</PMID><Article><ArticleTitle>A bad PMID</ArticleTitle></Article></MedlineCitation></PubmedArticle>
            <PubmedArticle><MedlineCitation><PMID>104</PMID><Article><ArticleTitle> </ArticleTitle></Article></MedlineCitation></PubmedArticle>
            <PubmedArticle><MedlineCitation><PMID>105</PMID><Article><ArticleTitle>Registered elsewhere</ArticleTitle><DataBankList><DataBank><DataBankName>ISRCTN</DataBankName><AccessionNumberList><AccessionNumber>NCT04368728</AccessionNumber></AccessionNumberList></DataBank></DataBankList></Article></MedlineCitation></PubmedArticle>
            <PubmedBookArticle><BookDocument><PMID>106</PMID></BookDocument></PubmedBookArticle>
            </PubmedArticleSet>
            """;

        var (publications, skipped) = PubMedAdapter.Parse(body.TrimStart(), ByNct);

        publications.Should().Equal(
            new StudyPublicationDraft(Pfizer.DevelopmentId, "101", "Effect of drug on H2O intake", "Journal of tests", "2019", "10.2/good"),
            new StudyPublicationDraft(Pfizer.DevelopmentId, "102", "Wirkung", null, "2020-02", null));
        skipped.Should().Be(2, "a PMID with a leading zero and an article without a title can't be kept");
    }
}
