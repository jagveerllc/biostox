using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// The dates by which the FDA is to decide on an application, which it doesn't publish itself: companies state them in
/// their current reports. EDGAR's full-text search finds the 8-K and 6-K documents that name a target date, a window at a
/// time, and of each document of a company that Biostox knows only the sentence with the date is kept
/// (<see cref="DecisionDateText"/>). A company's later filings change the record of a date they move, or that the FDA
/// didn't need, so filings are read in the order they were made: a window is small enough for one page, and halved when it
/// isn't. A filing that repeats what is stored changes nothing. The overlap covers filings that the search lists late.
/// </summary>
public sealed partial class DecisionDatesAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock, IFilerDirectory filers,
    IDecisionDirectory decisions) : ISourceAdapter
{
    public const int OverlapDays = 3;
    public const int WindowDays = 7;

    /// <summary>The FDA takes ten months from the filing date it sets, so what was said before this has come and gone.</summary>
    public const int BackfillDays = 330;

    private const string Query = "\"PDUFA\" OR \"BsUFA\" OR \"target action date\"";

    /// <summary>The search answers this many results at a time; a week has about 30.</summary>
    private const int PageSize = 100;

    public string Key => ExploreSources.SecDecisionsKey;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var settings = options.Value.Sources.Sec;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var window = (AwardWindow.Read(cursor) ?? AwardWindow.Starting(today.AddDays(-BackfillDays), WindowDays)).Within(today);
        var body = await http.GetAsync(Key, SecFilingsAdapter.Label, SearchUrl(settings.SearchUrl, window, today), "application/json", cancellationToken,
            userAgent: settings.UserAgent);
        var companies = (await filers.ListAsync(cancellationToken)).ToDictionary(f => f.Cik, StringComparer.Ordinal);
        var (hits, returned, total) = Hits(body, companies);
        if (total > PageSize && window.Days > 1)
            return window.Next([], returned, total, PageSize, parts: 1, today, OverlapDays, WindowDays);

        var drafts = new List<DevelopmentDraft>();
        var unread = 0;
        foreach (var company in hits.GroupBy(h => h.Filer.Cik, StringComparer.Ordinal))
        {
            var (drugs, known) = await decisions.ForAsync(company.Key, cancellationToken);
            var dates = known.ToList();
            foreach (var hit in company.OrderBy(h => h.Filed).ThenBy(h => h.Accession, StringComparer.Ordinal))
            {
                string html;
                try
                {
                    html = await http.GetAsync(Key, SecFilingsAdapter.Label, hit.Url(settings.ArchiveUrl), "text/html", cancellationToken, userAgent: settings.UserAgent);
                }
                catch (SourceFetchException e) when (e.Code == "http-404")
                {
                    unread++;
                    continue;
                }
                // One document that can't be read never fails the page.
                IReadOnlyList<DecisionDateText.Mention> mentions = [];
                if (!SourceJson.TryRead(() => (mentions = DecisionDateText.Find(DecisionDateText.Plain(html), hit.Filed, drugs)) is not null))
                    unread++;
                foreach (var mention in mentions)
                {
                    if (Merge(dates, company.Key, mention, hit.Filed) is { } decision)
                        drafts.Add(Draft(hit, decision, mention));
                }
            }
        }
        // A date that several filings of this page change is written once, as the last one says.
        return window.Next(drafts.GroupBy(d => d.Id, StringComparer.Ordinal).Select(g => g.Last()).ToList(), returned, total, PageSize, parts: 1, today, OverlapDays, WindowDays)
            with { Skipped = unread };
    }

    /// <summary>
    /// The record that <paramref name="mention"/> makes or changes, already put into <paramref name="dates"/>, or null when
    /// it says nothing new. A date belongs to one drug, or to the company while no filing names the drug with it.
    /// </summary>
    internal static KnownDecision? Merge(List<KnownDecision> dates, string cik, DecisionDateText.Mention mention, DateOnly filed)
    {
        bool Same(KnownDecision d) => d.Drug is null || mention.Drug is null || string.Equals(d.Drug, mention.Drug, StringComparison.OrdinalIgnoreCase);

        var stored = dates.Find(d => d.Due == mention.Date && Same(d));
        if (stored is null && mention.Moved)
        {
            // The date from before, or, when the sentence leaves it out, the only one it can be.
            var earlier = dates.Where(d => !d.Decided && Same(d) && d.Due != mention.Date && (mention.Before is null || d.Due == mention.Before)).ToList();
            stored = earlier.Count == 1 ? earlier[0] : null;
        }
        if (stored is null)
        {
            if (mention.Decided)
                return null;
            var id = $"{cik}-{mention.Date:yyyy-MM-dd}";
            if (dates.Any(d => d.NativeId == id))
                id = $"{id}-{NotInId().Replace((mention.Drug ?? "").ToLowerInvariant(), "-").Trim('-')}";
            stored = new KnownDecision(id, mention.Date, mention.Drug, filed, Decided: false);
            dates.Add(stored);
            return stored;
        }
        var now = stored with { Due = mention.Date, Drug = stored.Drug ?? mention.Drug, Decided = stored.Decided || mention.Decided };
        if (now == stored || stored.Filed > filed)
            return null;
        now = now with { Filed = filed };
        dates[dates.IndexOf(stored)] = now;
        return now;
    }

    private static DevelopmentDraft Draft(Hit hit, KnownDecision decision, DecisionDateText.Mention mention)
    {
        var company = hit.Filer.Name;
        var facts = new JsonObject();
        SourceJson.Set(facts, DevelopmentFacts.FdaEvent, FdaDates.Decision);
        SourceJson.Set(facts, DevelopmentFacts.DueDate, SourceJson.Iso(decision.Due));
        SourceJson.Set(facts, DevelopmentFacts.Status, decision.Decided ? FdaDates.Decided : FdaDates.Expected);
        SourceJson.Set(facts, DevelopmentFacts.Drug, decision.Drug);
        SourceJson.Set(facts, DevelopmentFacts.Form, hit.Form);
        SourceJson.Set(facts, DevelopmentFacts.AccessionNumber, hit.Accession);
        SourceJson.Set(facts, DevelopmentFacts.FilingDate, SourceJson.Iso(hit.Filed));
        SourceJson.Set(facts, DevelopmentFacts.Cik, hit.Filer.Cik);

        var about = decision.Drug ?? "an application";
        var summary = decision.Decided
            ? $"{company} says that the FDA decided on {about} before its target date, {SourceJson.Iso(decision.Due)}."
            : $"{company} says that the FDA is to decide on {about} by {SourceJson.Iso(decision.Due)}, its target date under the user fee program.";
        List<DraftSubject> subjects = [new(SubjectKind.Organization, company, DevelopmentWriter.FilerRole)];
        if (decision.Drug is { } drug)
            subjects.Add(new DraftSubject(SubjectKind.Intervention, drug, "Drug"));
        return new DevelopmentDraft(
            DevelopmentIds.FdaDecision(decision.NativeId), DevelopmentKind.FdaDate,
            decision.Drug is null ? $"FDA decision for {company}" : $"FDA decision on {decision.Drug} ({company})",
            summary, hit.Url("https://www.sec.gov/Archives/edgar/data"), SecFilingsAdapter.Publisher, ExploreSources.SecKey, decision.NativeId, hit.Filed, facts,
            new DraftEvidence(mention.Quote, "SourceText", $"Form {hit.Form} of {SourceJson.Iso(hit.Filed)}, {hit.Document}"),
            License, subjects, []);
    }

    private const string License =
        "EDGAR filings are public information from the U.S. Securities and Exchange Commission. Biostox keeps the sentence that states " +
        "the date and links to the filing. The date is the company's own account, and no SEC or FDA endorsement is implied.";

    internal static string SearchUrl(string baseUrl, AwardWindow window, DateOnly today) =>
        $"{baseUrl}?q={Uri.EscapeDataString(Query)}&forms=8-K,6-K&dateRange=custom&startdt={SourceJson.Iso(window.From)}&enddt={SourceJson.Iso(window.End(today))}&from={window.Offset}";

    /// <summary>The documents of known companies among a page of results, how many it has, and how many there are.</summary>
    private static (List<Hit> Hits, int Returned, int Total) Hits(string body, IReadOnlyDictionary<string, Filer> companies)
    {
        using var document = SourceJson.Parse(body, SecFilingsAdapter.Label);
        var root = document.RootElement;
        if (root.Number("hits", "total", "value") is not { } total)
            throw new SourceFetchException("invalid-response", $"{SecFilingsAdapter.Label} answered a search without a list of results.");
        var results = root.Items("hits", "hits").ToList();
        var hits = new List<Hit>();
        foreach (var result in results)
        {
            var id = result.Text("_id")?.Split(':');
            var filer = result.Texts("_source", "ciks").Select(SecFilingsAdapter.Cik).OfType<string>().Select(companies.GetValueOrDefault).OfType<Filer>().FirstOrDefault();
            if (filer is not null && id is [var accession, var file] && AccessionPattern().IsMatch(accession) && DocumentPattern().IsMatch(file)
                && SourceJson.Date(result.Text("_source", "file_date")) is { } filed && result.Text("_source", "form") is { } form && SecFilingsAdapter.Forms.Contains(form))
                hits.Add(new Hit(filer, accession, file, form, filed));
        }
        return (hits, results.Count, (int)Math.Min(total, int.MaxValue));
    }

    private sealed record Hit(Filer Filer, string Accession, string Document, string Form, DateOnly Filed)
    {
        public string Url(string archive) =>
            $"{archive.TrimEnd('/')}/{long.Parse(Filer.Cik, CultureInfo.InvariantCulture)}/{Accession.Replace("-", "")}/{Document}";
    }

    [GeneratedRegex(@"^\d{10}-\d{2}-\d{6}$")]
    private static partial Regex AccessionPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,150}\.html?$", RegexOptions.IgnoreCase)]
    private static partial Regex DocumentPattern();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotInId();
}
