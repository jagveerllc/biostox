using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// SEC EDGAR's submissions API (keyless, <c>GET /submissions/CIK##########.json</c>): one company a page, for every
/// issuer with a CIK (<see cref="IFilerDirectory"/>), in CIK order. A company's recent filings list (at least its last
/// year) makes one record per filing of the forms Biostox keeps (<see cref="Forms"/>) filed in the last
/// <c>BackfillDays</c>: its form, 8-K items as words, dates and the primary document's link, never the document's
/// text. Every page reads the whole window, so a company added to the issuer list gets its backfill on the next
/// sweep, and a filing already stored is unchanged. Each record carries its filer's CIK, which links it to the
/// company (no name matching). A sweep ends with the last company; the next run starts over. Requests carry the
/// operator's <c>UserAgent</c>, as SEC's fair access policy asks, and are spaced like every source's (about one a
/// second, well under SEC's ten). A CIK EDGAR doesn't know (404) is passed over.
/// </summary>
public sealed partial class SecFilingsAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock, IFilerDirectory filers)
    : ISourceAdapter
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);

    /// <summary>How far back every run reads. EDGAR's list of recent filings covers at least a year.</summary>
    public const int BackfillDays = 90;

    public const string Label = "SEC EDGAR";
    public const string Publisher = "U.S. Securities and Exchange Commission";

    public const string License =
        "EDGAR filings are public information from the U.S. Securities and Exchange Commission. Biostox keeps each filing's " +
        "form, items, dates and accession number and links to the filing on sec.gov; it copies none of the filing's text. " +
        "What a filing reports is the company's own account, and no SEC endorsement is implied.";

    /// <summary>The forms kept: current reports (8-K, and 6-K for foreign issuers), quarterly and annual reports, and their amendments.</summary>
    public static IReadOnlySet<string> Forms { get; } = new HashSet<string>(
        ["8-K", "8-K/A", "6-K", "6-K/A", "10-Q", "10-Q/A", "10-K", "10-K/A", "20-F", "20-F/A"], StringComparer.Ordinal);

    /// <summary>Form 8-K's items (EDGAR's codes), as words.</summary>
    public static IReadOnlyDictionary<string, string> ItemNames { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["1.01"] = "Material definitive agreement",
        ["1.02"] = "Termination of a material agreement",
        ["1.03"] = "Bankruptcy or receivership",
        ["1.04"] = "Mine safety",
        ["1.05"] = "Material cybersecurity incident",
        ["2.01"] = "Acquisition or disposition of assets",
        ["2.02"] = "Results of operations",
        ["2.03"] = "New financial obligation",
        ["2.04"] = "Accelerated financial obligation",
        ["2.05"] = "Exit or disposal costs",
        ["2.06"] = "Material impairment",
        ["3.01"] = "Delisting or listing transfer",
        ["3.02"] = "Unregistered sale of equity",
        ["3.03"] = "Change to security holders' rights",
        ["4.01"] = "Change of accountant",
        ["4.02"] = "Non-reliance on financial statements",
        ["5.01"] = "Change in control",
        ["5.02"] = "Director or officer change",
        ["5.03"] = "Bylaws or fiscal year change",
        ["5.04"] = "Benefit plan trading suspension",
        ["5.05"] = "Code of ethics change",
        ["5.06"] = "Shell company status change",
        ["5.07"] = "Shareholder vote",
        ["5.08"] = "Shareholder director nominations",
        ["6.01"] = "Asset-backed securities information",
        ["6.02"] = "Change of servicer or trustee",
        ["6.03"] = "Change in credit enhancement",
        ["6.04"] = "Missed distribution",
        ["6.05"] = "Securities Act updating disclosure",
        ["6.06"] = "Static pool",
        ["7.01"] = "Regulation FD disclosure",
        ["8.01"] = "Other events",
        ["9.01"] = "Financial statements and exhibits"
    };

    /// <summary>The item nearly every 8-K carries alongside its news: left out of the title when there are others.</summary>
    public const string ExhibitsItem = "9.01";

    public string Key => ExploreSources.SecKey;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var settings = options.Value.Sources.Sec;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var all = await filers.ListAsync(cancellationToken);
        var after = After(cursor);
        var index = after is null ? 0 : IndexAfter(all, after);
        if (index >= all.Count)
            // No issuer has a CIK, or the list shrank past the cursor: the sweep is over.
            return new SourcePage([], SourceCursor.Start, Done: true);

        var filer = all[index];
        var last = index == all.Count - 1;
        var next = last ? SourceCursor.Start : ToCursor(filer.Cik);
        string body;
        try
        {
            body = await http.GetAsync(Key, Label, Url(settings.BaseUrl, filer.Cik), "application/json", cancellationToken,
                userAgent: settings.UserAgent);
        }
        catch (SourceFetchException e) when (e.Code == "http-404")
        {
            return new SourcePage([], next, last);
        }
        var (drafts, skipped) = Parse(body, filer, today.AddDays(-BackfillDays), today);
        return new SourcePage(drafts, next, last, skipped);
    }

    public static string Url(string baseUrl, string cik) => $"{baseUrl.TrimEnd('/')}/submissions/CIK{cik}.json";

    /// <summary>The filings of one company's submissions document filed from <paramref name="from"/> on, and how many couldn't be read.</summary>
    public static (List<DevelopmentDraft> Drafts, int Skipped) Parse(string body, Filer filer, DateOnly from, DateOnly today)
    {
        using var document = SourceJson.Parse(body, Label);
        var root = document.RootElement;
        if (root.Get("filings", "recent") is not { ValueKind: JsonValueKind.Object } recent
            || recent.Get("accessionNumber") is not { ValueKind: JsonValueKind.Array } accessions)
            throw new SourceFetchException("invalid-response", $"{Label} answered without a list of filings.");
        if (root.Text("cik") is { } answered && Cik(answered) != filer.Cik)
            throw new SourceFetchException("invalid-response", $"{Label} answered for another company.");

        var company = new Company(filer, root.Text("name"), root.Text("sic"), root.Text("sicDescription"));
        var columns = Columns.Read(recent);
        var latest = today.AddDays(SourceJson.MaxDaysAhead);
        var drafts = new List<DevelopmentDraft>();
        var skipped = 0;
        for (var i = 0; i < accessions.GetArrayLength(); i++)
        {
            var form = columns.Form(i);
            if (form is null || !Forms.Contains(form))
                continue;
            var date = SourceJson.Date(columns.FilingDate(i));
            if (date is null)
            {
                skipped++;
                continue;
            }
            if (date < from || date > latest)
                continue;
            var index = i;
            if (SourceJson.Record(() => Draft(company, columns, index, form, date.Value)) is { } draft)
                drafts.Add(draft);
            else
                skipped++;
        }
        return (drafts, skipped);
    }

    private static DevelopmentDraft? Draft(Company company, Columns columns, int i, string form, DateOnly filed)
    {
        var accession = columns.Accession(i);
        if (accession is null || !AccessionPattern().IsMatch(accession))
            return null;
        var reportDate = SourceJson.Date(columns.ReportDate(i));
        var codes = ItemCodes(columns.Items(i));
        var items = codes.Select(ItemName).ToList();
        var cik = company.Filer.Cik;
        var url = DocumentUrl(cik, accession, columns.PrimaryDocument(i));
        var name = company.Filer.Name;

        var facts = new JsonObject();
        SourceJson.Set(facts, DevelopmentFacts.Form, form);
        SourceJson.Set(facts, DevelopmentFacts.AccessionNumber, accession);
        SourceJson.Set(facts, DevelopmentFacts.FilingDate, SourceJson.Iso(filed));
        SourceJson.Set(facts, DevelopmentFacts.ReportDate, reportDate is { } r ? SourceJson.Iso(r) : null);
        SourceJson.Set(facts, DevelopmentFacts.Items, items);
        SourceJson.Set(facts, DevelopmentFacts.ItemCodes, codes);
        SourceJson.Set(facts, DevelopmentFacts.Cik, cik);
        SourceJson.Set(facts, DevelopmentFacts.Filer, company.EdgarName);
        SourceJson.Set(facts, DevelopmentFacts.Sic, company.Sic is { } sic && SicPattern().IsMatch(sic) ? sic : null);
        SourceJson.Set(facts, DevelopmentFacts.Industry, company.Industry);

        var summary = Summary(name, cik, form, filed, reportDate, codes);
        return new DevelopmentDraft(
            DevelopmentIds.Filing(accession), DevelopmentKind.Filing, Title(name, form, codes, reportDate), summary, url, Publisher,
            ExploreSources.SecKey, accession, filed, facts,
            new DraftEvidence(summary, "EditorialSummary",
                "submissions: cik; name; sic; filings.recent[]: accessionNumber, form, filingDate, reportDate, items, primaryDocument"),
            License,
            [new DraftSubject(SubjectKind.Organization, company.EdgarName ?? name, "Filer")],
            []);
    }

    /// <summary>
    /// "AbbVie Inc. 8-K: Results of operations", "Novo Nordisk A/S 6-K: Report of a foreign private issuer",
    /// "Amgen Inc. 10-Q: Quarterly report for the period ended 2026-09-30"; an amendment ends "(amendment)".
    /// </summary>
    public static string Title(string company, string form, IReadOnlyList<string> codes, DateOnly? reportDate)
    {
        var amendment = form.EndsWith("/A", StringComparison.Ordinal);
        var period = reportDate is { } r ? $" for the period ended {SourceJson.Iso(r)}" : "";
        var what = (amendment ? form[..^2] : form) switch
        {
            "8-K" => codes.Count == 0
                ? "Current report"
                : string.Join(", ", (codes.Count > 1 ? codes.Where(c => c != ExhibitsItem) : codes).Select(ItemName)),
            "6-K" => "Report of a foreign private issuer",
            "10-Q" => "Quarterly report" + period,
            "10-K" or "20-F" => "Annual report" + period,
            _ => "Filing"
        };
        return $"{company} {form}: {what}{(amendment ? " (amendment)" : "")}";
    }

    private static string Summary(string company, string cik, string form, DateOnly filed, DateOnly? reportDate, IReadOnlyList<string> codes)
    {
        var baseForm = form.EndsWith("/A", StringComparison.Ordinal) ? form[..^2] : form;
        var text = $"EDGAR lists a Form {form} filed by {company} (CIK {cik}) on {SourceJson.Iso(filed)}";
        if (reportDate is { } r)
            text += baseForm is "8-K" or "6-K" ? $" for an event on {SourceJson.Iso(r)}" : $" for the period ended {SourceJson.Iso(r)}";
        if (codes.Count > 0)
            text += ", reporting " + string.Join(" and ", codes.Select(c => $"item {c} ({ItemName(c).ToLowerInvariant()})"));
        return text + ". The filing, not this record, says what the company reported.";
    }

    public static string ItemName(string code) => ItemNames.TryGetValue(code, out var name) ? name : $"Item {code}";

    /// <summary>EDGAR's comma-separated item codes (<c>2.02,9.01</c>), the well-formed ones in order without repeats.</summary>
    public static List<string> ItemCodes(string? items) =>
        (items ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Where(c => ItemPattern().IsMatch(c)).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// The primary document on sec.gov, or the filing's index page when EDGAR names no document or one that isn't a
    /// plain relative path.
    /// </summary>
    public static string DocumentUrl(string cik, string accession, string? primaryDocument)
    {
        var folder = $"https://www.sec.gov/Archives/edgar/data/{long.Parse(cik, CultureInfo.InvariantCulture)}/{accession.Replace("-", "")}/";
        return primaryDocument is { Length: <= 200 } document && DocumentPattern().IsMatch(document) && !document.Contains("..", StringComparison.Ordinal)
            ? folder + document
            : folder + accession + "-index.htm";
    }

    /// <summary>A CIK as 10 digits with leading zeros, or null when <paramref name="text"/> isn't one.</summary>
    public static string? Cik(string? text) =>
        text is { Length: > 0 and <= 10 } && text.All(char.IsAsciiDigit) ? text.PadLeft(10, '0') : null;

    private static string? After(SourceCursor cursor)
    {
        if (cursor.Value is null)
            return null;
        try
        {
            return JsonSerializer.Deserialize<SweepCursor>(cursor.Value, SourceJson.Options) is { After: { } after } ? Cik(after) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static SourceCursor ToCursor(string cik) => new(JsonSerializer.Serialize(new SweepCursor(cik), SourceJson.Options));

    private static int IndexAfter(IReadOnlyList<Filer> all, string after)
    {
        for (var i = 0; i < all.Count; i++)
        {
            if (string.CompareOrdinal(all[i].Cik, after) > 0)
                return i;
        }
        return all.Count;
    }

    private sealed record SweepCursor(string After);

    private sealed record Company(Filer Filer, string? EdgarName, string? Sic, string? Industry);

    /// <summary>EDGAR's recent filings as parallel arrays, read by position.</summary>
    private sealed class Columns(JsonElement recent)
    {
        private readonly JsonElement[] _accession = Array(recent, "accessionNumber");
        private readonly JsonElement[] _form = Array(recent, "form");
        private readonly JsonElement[] _filingDate = Array(recent, "filingDate");
        private readonly JsonElement[] _reportDate = Array(recent, "reportDate");
        private readonly JsonElement[] _items = Array(recent, "items");
        private readonly JsonElement[] _primaryDocument = Array(recent, "primaryDocument");

        public static Columns Read(JsonElement recent) => new(recent);

        public string? Accession(int i) => At(_accession, i);
        public string? Form(int i) => At(_form, i);
        public string? FilingDate(int i) => At(_filingDate, i);
        public string? ReportDate(int i) => At(_reportDate, i);
        public string? Items(int i) => At(_items, i);
        public string? PrimaryDocument(int i) => At(_primaryDocument, i);

        private static JsonElement[] Array(JsonElement recent, string name) => recent.Items(name).ToArray();

        private static string? At(JsonElement[] column, int i) => i < column.Length ? column[i].Text() : null;
    }

    [GeneratedRegex(@"^\d{10}-\d{2}-\d{6}$")]
    private static partial Regex AccessionPattern();

    [GeneratedRegex(@"^\d{1,2}\.\d{2}$")]
    private static partial Regex ItemPattern();

    [GeneratedRegex(@"^\d{4}$")]
    private static partial Regex SicPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*(/[A-Za-z0-9._-]+)*$")]
    private static partial Regex DocumentPattern();
}
