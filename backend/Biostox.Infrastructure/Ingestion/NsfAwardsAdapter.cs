using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain;
using Biostox.Domain.Intelligence;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// NSF Award Search API v1 (<c>GET /awards.json</c>): awards by award date (both <c>dateStart</c> and
/// <c>dateEnd</c>, mm/dd/yyyy) matching the configured keywords, 25 a page by offset (at most 3,000 results a query).
/// The keyword parameter takes fewer than 254 characters, so the keywords are sent as OR groups, one query each. The
/// API returns whole award records (its <c>printFields</c> is ignored); only the fields read below are kept, never the
/// abstract or investigator and contact details. The classifier then applies the collection's exclusions. An award
/// dated ahead of today is skipped.
/// </summary>
public sealed class NsfAwardsAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock, IGazetteer gazetteer)
    : IAwardSource
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>How far back the first run starts.</summary>
    public const int BackfillDays = 90;

    public const string Label = "NSF Awards";
    public const string Publisher = "U.S. National Science Foundation";
    public const int PageSize = 25;
    public const int MaxResults = 3_000;
    public const int MaxKeywordLength = 250;
    public const int OverlapDays = 7;

    /// <summary>The research topics awards are searched for, in each award's full record: the queries the bundled collection was built from.</summary>
    public static IReadOnlyList<string> Keywords { get; } =
    [
        "fermentation", "biomanufacturing", "biofuel", "synthetic biology", "biosensor", "bioremediation",
        "soil microbiome", "wastewater", "aquaculture", "crop genome", "food safety", "cultured meat",
        "plant microbiome", "genome editing", "protein engineering", "RNA"
    ];

    public string Key => ExploreSources.Nsf;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var groups = KeywordGroups(Keywords);
        var window = AwardWindow.Read(cursor) is { } stored && stored.Part < groups.Count
            ? stored.Within(today)
            : AwardWindow.Starting(today.AddDays(-BackfillDays));
        return await ReadAsync(Key, window, today, cancellationToken);
    }

    public async Task<SourcePage> ReadAsync(string key, AwardWindow window, DateOnly until, CancellationToken cancellationToken)
    {
        var groups = KeywordGroups(Keywords);
        // The keywords may be fewer than when the window was stored.
        var part = Math.Min(window.Part, groups.Count - 1);
        var body = await http.GetAsync(key, Label, Url(options.Value.Sources.Nsf.BaseUrl, groups[part], window, until), "application/json", cancellationToken);
        return Parse(body, window with { Part = part }, groups.Count, until, gazetteer);
    }

    /// <summary>The keywords as OR queries under the API's length limit; a term with a space is quoted.</summary>
    public static IReadOnlyList<string> KeywordGroups(IEnumerable<string> keywords)
    {
        var groups = new List<string>();
        var current = new StringBuilder();
        foreach (var keyword in keywords.Select(k => k.Trim()).Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var term = keyword.Contains(' ') ? $"\"{keyword}\"" : keyword;
            if (current.Length > 0 && current.Length + " OR ".Length + term.Length > MaxKeywordLength)
            {
                groups.Add(current.ToString());
                current.Clear();
            }
            current.Append(current.Length > 0 ? " OR " : "").Append(term);
        }
        if (current.Length > 0)
            groups.Add(current.ToString());
        return groups;
    }

    public static string Url(string baseUrl, string keywords, AwardWindow window, DateOnly today) =>
        baseUrl.TrimEnd('/') + "/awards.json?" + string.Join('&',
            "keyword=" + Uri.EscapeDataString(keywords),
            "dateStart=" + Uri.EscapeDataString(Us(window.From)),
            "dateEnd=" + Uri.EscapeDataString(Us(window.End(today))),
            $"rpp={PageSize}", $"offset={window.Offset}", "sortKey=startDate");

    public static SourcePage Parse(string body, AwardWindow window, int parts, DateOnly today, IGazetteer gazetteer)
    {
        using var document = SourceJson.Parse(body, Label);
        var response = document.RootElement.Get("response");
        if (response?.Items("serviceNotification").FirstOrDefault() is { ValueKind: JsonValueKind.Object } notice)
            throw new SourceFetchException("source-error",
                $"{Label} answered {StoredText.Cut(notice.Text("notificationCode") ?? "an error", 40)}: {StoredText.Cut(notice.Text("notificationMessage") ?? "no message", 200)}");
        if (response?.Get("award") is not { ValueKind: JsonValueKind.Array } awards)
            throw new SourceFetchException("invalid-response", $"{Label} answered without an award list.");
        var total = response.Value.Number("metadata", "totalCount") ?? awards.GetArrayLength();
        var latest = today.AddDays(SourceJson.MaxDaysAhead);
        var drafts = awards.EnumerateArray().Select(a => SourceJson.Record(() => Draft(a, gazetteer, latest))).OfType<DevelopmentDraft>().ToList();
        return window.Next(drafts, awards.GetArrayLength(), (int)Math.Min(total, int.MaxValue), MaxResults, parts, today, OverlapDays);
    }

    private static DevelopmentDraft? Draft(JsonElement award, IGazetteer gazetteer, DateOnly latest)
    {
        var id = award.Text("id");
        var title = award.Text("title");
        var date = SourceJson.Date(award.Text("date"));
        if (id is null || !id.All(char.IsAsciiDigit) || title is null || date is null || date > latest)
            return null;
        var organization = award.Text("awardeeName");

        var facts = new JsonObject();
        SourceJson.Set(facts, DevelopmentFacts.AwardId, id);
        SourceJson.Set(facts, DevelopmentFacts.Program, award.Text("fundProgramName"));
        SourceJson.Set(facts, DevelopmentFacts.Amount, award.Number("estimatedTotalAmt"));
        SourceJson.Set(facts, DevelopmentFacts.StartDate, SourceJson.Date(award.Text("startDate")) is { } start ? SourceJson.Iso(start) : null);
        SourceJson.Set(facts, DevelopmentFacts.EndDate, SourceJson.Date(award.Text("expDate")) is { } end ? SourceJson.Iso(end) : null);
        SourceJson.Set(facts, DevelopmentFacts.AwardDate, SourceJson.Iso(date.Value));
        SourceJson.Set(facts, DevelopmentFacts.Organization, organization);

        var summary = $"NSF award {id}, recorded {SourceJson.Iso(date.Value)}, supports {organization ?? "an organization not stated"}. " +
                      "The award title identifies the research topic below; this funding record does not establish completed results.";
        return new DevelopmentDraft(
            DevelopmentIds.NsfAward(id), DevelopmentKind.ResearchAward, title, summary,
            "https://www.nsf.gov/awardsearch/showAward?AWD_ID=" + id, Publisher, ExploreSources.Nsf, id, date.Value, facts,
            new DraftEvidence(summary, "EditorialSummary", "date; awardeeName; title"), ClinicalTrialsAdapter.License,
            organization is null ? [] : [new DraftSubject(SubjectKind.Organization, organization, "Awardee")],
            NihReporterAdapter.AwardeePlace(gazetteer, award.Text("awardeeCity"), award.Text("awardeeStateCode"),
                award.Text("awardeeCountryCode"), "awardeeCity/awardeeStateCode"));
    }

    private static string Us(DateOnly date) => date.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
}
