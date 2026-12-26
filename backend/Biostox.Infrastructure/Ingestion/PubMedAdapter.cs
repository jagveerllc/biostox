using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// PubMed through NCBI's E-utilities (keyless): the journal articles indexed under the stored studies' NCT numbers
/// (PubMed's "secondary source ID", <c>NCT…[si]</c>). A page is up to <see cref="StudiesPerPage"/> stored studies in id
/// order (<see cref="IStudyDirectory"/>): one <c>esearch</c> for all their numbers, then <c>efetch</c> of the articles
/// in chunks of <see cref="ArticlesPerFetch"/>. An article is kept for each study of the page its ClinicalTrials.gov
/// data bank lists, unless its publication types make it something other than a report (<see cref="LeftOut"/>):
/// its PMID, title, journal, date and DOI, never the abstract or authors. A sweep ends with the last study; the next
/// run starts over a day later (<see cref="Interval"/>). The cursor remembers when the last complete sweep began, so
/// an article new to a study that sweep already asked about is news (<see cref="PublicationBatch.ChangesFrom"/>);
/// the first sweep records none. Requests are spaced like every source's (about one a second, under NCBI's three)
/// and carry <c>tool=biostox</c> and the operator's <c>Email</c> when set, as NCBI asks.
/// </summary>
public sealed class PubMedAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock, IStudyDirectory studies)
    : ISourceAdapter
{
    public const string Label = "PubMed";
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);
    public const int StudiesPerPage = 100;
    public const int ArticlesPerFetch = 25;

    /// <summary>The most articles one page reads (esearch pages of 1,000): far more than 100 studies' reports.</summary>
    public const int MaxArticlesPerPage = 3000;

    private const int SearchPage = 1000;

    /// <summary>Publication types that aren't a report of the study: reviews, commentary, corrections, protocols, preprints.</summary>
    public static IReadOnlySet<string> LeftOut { get; } = new HashSet<string>(
    [
        "Review", "Systematic Review", "Meta-Analysis", "Scoping Review", "Comment", "Editorial", "Letter", "News",
        "Newspaper Article", "Published Erratum", "Retraction of Publication", "Retracted Publication", "Expression of Concern",
        "Clinical Trial Protocol", "Preprint", "Practice Guideline", "Guideline", "Congress", "Interview", "Biography",
        "Portrait", "Lecture", "Address", "Patient Education Handout"
    ], StringComparer.OrdinalIgnoreCase);

    public string Key => ExploreSources.PubMedKey;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var settings = options.Value.Sources.PubMed;
        var sweep = Read(cursor);
        var started = sweep.Started ?? clock.GetUtcNow().ToUniversalTime();
        var batch = await studies.NextAsync(sweep.After, StudiesPerPage, cancellationToken);
        var last = batch.Count < StudiesPerPage;
        var incomplete = sweep.Incomplete?.ToHashSet(StringComparer.Ordinal) ?? [];
        SourceCursor Next() => new(Write(new Sweep(last ? null : batch[^1].DevelopmentId,
            last ? null : started, last ? started : sweep.Checked, incomplete.Count == 0 ? null : incomplete.ToArray())));
        if (batch.Count == 0)
            return new SourcePage([], Next(), Done: true);

        var (pmids, omitted) = await SearchAsync(settings, batch, cancellationToken);
        var byNct = batch.ToDictionary(s => s.Nct, s => s.DevelopmentId, StringComparer.Ordinal);
        var publications = new List<StudyPublicationDraft>();
        var alerts = new HashSet<PublicationAlert>();
        var skipped = omitted;
        foreach (var chunk in pmids.Chunk(ArticlesPerFetch))
        {
            var body = await http.GetAsync(Key, Label, FetchUrl(settings, chunk), "application/xml", cancellationToken);
            var result = ParseResponse(body, byNct);
            // Compare before publication filters. Refuse a short, repeated or substituted response so the runner retries
            // this page from its last committed cursor. An article that stays missing (PubMed deletes some) must not
            // stop the studies after it: after a few tries it is skipped, which marks the page's studies incomplete.
            var returned = result.Returned.ToHashSet(StringComparer.Ordinal);
            if (returned.Count != result.Returned.Count || !returned.IsSubsetOf(chunk) || (returned.Count < chunk.Length && !GiveUp(batch[0].DevelopmentId)))
                throw new SourceFetchException("invalid-response", $"{Label} returned an incomplete or unexpected article set.");
            skipped += chunk.Length - returned.Count;
            publications.AddRange(result.Publications);
            alerts.UnionWith(result.Alerts);
            skipped += result.Skipped;
        }
        // Remember only studies from capped or unreadable pages. A later recovery for these
        // studies is backfill, even when page boundaries change between sweeps.
        var backfill = batch.Where(s => incomplete.Remove(s.DevelopmentId)).Select(s => s.DevelopmentId).ToHashSet();
        if (skipped > 0)
            incomplete.UnionWith(batch.Select(s => s.DevelopmentId));
        return new SourcePage([], Next(), last, skipped)
        {
            Publications = new PublicationBatch(publications, sweep.Checked) { Alerts = [.. alerts], Backfill = backfill }
        };
    }

    /// <summary>How often a page with missing articles is tried before it goes on without them.</summary>
    public const int MaxShortAnswers = 3;

    private (string Page, int Times) _short = ("", 0);

    /// <summary>
    /// Whether the page has now been short of articles <see cref="MaxShortAnswers"/> times in a row. Counted in memory:
    /// a restarted worker counts again.
    /// </summary>
    private bool GiveUp(string page)
    {
        _short = (page, _short.Page == page ? _short.Times + 1 : 1);
        return _short.Times >= MaxShortAnswers;
    }

    private async Task<(List<string> Pmids, int Omitted)> SearchAsync(PubMedSourceOptions settings, IReadOnlyList<StoredStudy> batch, CancellationToken ct)
    {
        var term = string.Join(" OR ", batch.Select(s => s.Nct + "[si]"));
        var pmids = new List<string>();
        int? total = null;
        for (var start = 0; start < MaxArticlesPerPage; start += SearchPage)
        {
            var body = await http.GetAsync(Key, Label, SearchUrl(settings, term, start), "application/json", ct);
            var (ids, count) = ParseSearch(body, start);
            if (total is not null && total != count)
                throw new SourceFetchException("invalid-response", $"{Label} changed the result count during paging.");
            total = count;
            pmids.AddRange(ids);
            if (start + SearchPage >= count)
                break;
        }
        if (pmids.Distinct(StringComparer.Ordinal).Count() != pmids.Count)
            throw new SourceFetchException("invalid-response", $"{Label} returned duplicate search results.");
        return (pmids, total.GetValueOrDefault() - pmids.Count);
    }

    public static string SearchUrl(PubMedSourceOptions settings, string term, int start) =>
        $"{settings.BaseUrl.TrimEnd('/')}/esearch.fcgi?db=pubmed&retmode=json&retmax={SearchPage}&retstart={start}" +
        $"&term={Uri.EscapeDataString(term)}{Contact(settings)}";

    public static string FetchUrl(PubMedSourceOptions settings, IEnumerable<string> pmids) =>
        $"{settings.BaseUrl.TrimEnd('/')}/efetch.fcgi?db=pubmed&retmode=xml&id={string.Join(',', pmids)}{Contact(settings)}";

    private static string Contact(PubMedSourceOptions settings) =>
        "&tool=biostox" + (string.IsNullOrWhiteSpace(settings.Email) ? "" : "&email=" + Uri.EscapeDataString(settings.Email.Trim()));

    /// <summary>The PMIDs of an esearch answer (digits only) and how many it says there are.</summary>
    public static (List<string> Pmids, int Count) ParseSearch(string body, int start = 0)
    {
        using var document = SourceJson.Parse(body, Label);
        if (document.RootElement.Get("esearchresult") is not { ValueKind: JsonValueKind.Object } result)
            throw new SourceFetchException("invalid-response", $"{Label} answered without a search result.");
        if (result.Text("ERROR") is { } error)
            throw new SourceFetchException("invalid-response", $"{Label} refused the search: {SourceJson.Clean(error)}");
        // The caller advances by SearchPage. A short or repeated page would skip articles and could
        // make an existing publication look new when the next sweep finally finds it.
        if (!int.TryParse(result.Text("count"), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || result.Get("idlist") is not { ValueKind: JsonValueKind.Array } list
            || list.GetArrayLength() != Math.Clamp(count - start, 0, SearchPage)
            || (result.Get("retstart") is not null && result.Number("retstart") != start))
            throw new SourceFetchException("invalid-response", $"{Label} returned an incomplete or unexpected search page.");
        var ids = result.Texts("idlist").Where(Domain.Intelligence.StudyPublication.IsPmid).ToList();
        if (ids.Count != list.GetArrayLength())
            throw new SourceFetchException("invalid-response", $"{Label} returned an invalid PMID.");
        return (ids, count);
    }

    /// <summary>
    /// The articles of an efetch answer that a study of the page reports (by NCT number), as publications of those
    /// studies, and how many articles couldn't be read.
    /// </summary>
    public static (List<StudyPublicationDraft> Publications, int Skipped) Parse(string body, IReadOnlyDictionary<string, string> studiesByNct)
    {
        var result = ParseResponse(body, studiesByNct);
        return (result.Publications, result.Skipped);
    }

    private sealed record ArticleSet(List<StudyPublicationDraft> Publications, List<PublicationAlert> Alerts,
        List<string> Returned, int Skipped);

    private static ArticleSet ParseResponse(string body, IReadOnlyDictionary<string, string> studiesByNct)
    {
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(new StringReader(body), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true
            });
            document = XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            throw new SourceFetchException("invalid-response", $"{Label} answered with XML that doesn't parse.", inner: e);
        }
        if (document.Root?.Name.LocalName != "PubmedArticleSet")
            throw new SourceFetchException("invalid-response", $"{Label} answered without a set of articles.");

        var publications = new List<StudyPublicationDraft>();
        var skipped = 0;
        var alerts = new List<PublicationAlert>();
        var returned = document.Root.Elements("PubmedBookArticle").Select(b => b.Element("BookDocument")?.Element("PMID")?.Value.Trim())
            .OfType<string>().ToList();
        foreach (var article in document.Root.Elements("PubmedArticle"))
        {
            var citation = article.Element("MedlineCitation");
            var details = citation?.Element("Article");
            var pmid = citation?.Element("PMID")?.Value.Trim();
            var types = details?.Element("PublicationTypeList")?.Elements("PublicationType")
                .Select(t => t.Value.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            if (pmid is not null && StudyPublication.IsPmid(pmid))
            {
                returned.Add(pmid);
                // Direct warnings and the reverse link on a separately indexed notice are both
                // authoritative. Neither requires a usable title or a repeated study identifier.
                if (types.Contains("Retracted Publication"))
                    alerts.Add(new(pmid, PublicationWarning.Retraction));
                if (types.Contains("Expression of Concern"))
                    alerts.Add(new(pmid, PublicationWarning.ExpressionOfConcern));
                foreach (var relation in citation?.Element("CommentsCorrectionsList")?.Elements("CommentsCorrections") ?? [])
                {
                    var target = relation.Element("PMID")?.Value.Trim();
                    switch ((string?)relation.Attribute("RefType"))
                    {
                        case "RetractionIn": alerts.Add(new(pmid, PublicationWarning.Retraction)); break;
                        case "ExpressionOfConcernIn": alerts.Add(new(pmid, PublicationWarning.ExpressionOfConcern)); break;
                        case "RetractionOf" when StudyPublication.IsPmid(target):
                            alerts.Add(new(target!, PublicationWarning.Retraction)); break;
                        case "ExpressionOfConcernFor" when StudyPublication.IsPmid(target):
                            alerts.Add(new(target!, PublicationWarning.ExpressionOfConcern)); break;
                    }
                }
            }
            var title = Title(details);
            if (details is null || pmid is null || !Domain.Intelligence.StudyPublication.IsPmid(pmid) || title is null)
            {
                skipped++;
                continue;
            }
            if (types.Any(LeftOut.Contains))
                continue;
            var trials = details.Element("DataBankList")?.Elements("DataBank")
                .Where(b => string.Equals(b.Element("DataBankName")?.Value.Trim(), "ClinicalTrials.gov", StringComparison.OrdinalIgnoreCase))
                .SelectMany(b => b.Element("AccessionNumberList")?.Elements("AccessionNumber") ?? [])
                .Select(a => a.Value.Trim().ToUpperInvariant())
                .Distinct(StringComparer.Ordinal) ?? [];
            var journal = details.Element("Journal");
            var name = Text(journal?.Element("Title")) ?? Text(journal?.Element("ISOAbbreviation"));
            var date = PublishedOn(details);
            var doi = Doi(article, details);
            foreach (var nct in trials)
            {
                if (studiesByNct.TryGetValue(nct, out var id))
                    publications.Add(new StudyPublicationDraft(id, pmid, title, name, date, doi));
            }
        }
        return new(publications, alerts, returned, skipped);
    }

    /// <summary>The article's title (its own markup's text), or the vernacular title when PubMed gives no English one.</summary>
    private static string? Title(XElement? details) =>
        Text(details?.Element("ArticleTitle")) ?? Text(details?.Element("VernacularTitle"));

    /// <summary>The electronic publication date when PubMed has one, else the issue's (<c>MedlineDate</c>: its year).</summary>
    public static string? PublishedOn(XElement details)
    {
        var electronic = details.Elements("ArticleDate").FirstOrDefault(d => (string?)d.Attribute("DateType") is null or "Electronic");
        if (electronic is not null && Date(electronic) is { } e)
            return e;
        var issue = details.Element("Journal")?.Element("JournalIssue")?.Element("PubDate");
        if (issue is null)
            return null;
        if (Date(issue) is { } d)
            return d;
        var medline = issue.Element("MedlineDate")?.Value.Trim();
        return medline is { Length: >= 4 } && medline[..4].All(char.IsAsciiDigit) ? medline[..4] : null;
    }

    private static readonly string[] Months = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    /// <summary><c>Year</c>, <c>Month</c> (a number or English abbreviation) and <c>Day</c> as precise as given.</summary>
    private static string? Date(XElement element)
    {
        var yearText = element.Element("Year")?.Value.Trim();
        if (yearText is not { Length: 4 } || !int.TryParse(yearText, NumberStyles.None, CultureInfo.InvariantCulture, out var year) || year < 1800)
            return null;
        var monthText = element.Element("Month")?.Value.Trim();
        if (string.IsNullOrEmpty(monthText))
            return yearText;
        var month = int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            ? m
            : Array.IndexOf(Months, monthText.Length >= 3 ? monthText[..3].ToLowerInvariant() : monthText) + 1;
        if (month is < 1 or > 12)
            return yearText;
        var dayText = element.Element("Day")?.Value.Trim();
        if (int.TryParse(dayText, NumberStyles.None, CultureInfo.InvariantCulture, out var day) && day >= 1 && day <= DateTime.DaysInMonth(year, month))
            return new DateOnly(year, month, day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"{yearText}-{month:00}";
    }

    private static string? Doi(XElement article, XElement details)
    {
        var located = details.Elements("ELocationID")
            .FirstOrDefault(e => (string?)e.Attribute("EIdType") == "doi" && (string?)e.Attribute("ValidYN") != "N");
        var listed = article.Element("PubmedData")?.Element("ArticleIdList")?.Elements("ArticleId")
            .FirstOrDefault(e => (string?)e.Attribute("IdType") == "doi");
        return Text(located) ?? Text(listed);
    }

    private static string? Text(XElement? element) =>
        element is null ? null : SourceJson.Clean(element.Value) is { Length: > 0 } text ? text : null;

    private sealed record Sweep(string? After, DateTimeOffset? Started, DateTimeOffset? Checked, string[]? Incomplete = null);

    private static Sweep Read(SourceCursor cursor)
    {
        if (cursor.Value is null)
            return new Sweep(null, null, null);
        try
        {
            var sweep = JsonSerializer.Deserialize<Sweep>(cursor.Value, SourceJson.Options) ?? new Sweep(null, null, null);
            // A cursor in the middle of a sweep has both where it is and when the sweep began.
            return sweep.After is null || sweep.Started is null ? sweep with { After = null, Started = null } : sweep;
        }
        catch (JsonException)
        {
            return new Sweep(null, null, null);
        }
    }

    private static string Write(Sweep sweep) => JsonSerializer.Serialize(sweep, SourceJson.Options);
}
