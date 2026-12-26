using System.Globalization;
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
/// The bioRxiv API's content detail (<c>GET /details/{server}/{from}/{to}/{cursor}</c>), for bioRxiv or medRxiv:
/// preprints posted in a date window, 30 a call, paged by the <c>cursor</c> offset. Each version is its own result; a
/// preprint keeps one record (its DOI), which a later version updates. Preprints in an excluded category
/// (<see cref="Excluded"/>) make no record. Only the DOI, title, version, date, category,
/// type, licence, published DOI and the corresponding author's institution are kept: never the abstract, authors or
/// full text. A sweep re-reads the last two days, where late postings land.
/// </summary>
public sealed class PreprintAdapter : ISourceAdapter
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>How far back the first run starts.</summary>
    public const int BackfillDays = 30;

    public const int OverlapDays = 2;

    private readonly SourceClient _http;
    private readonly IOptions<IngestionOptions> _options;
    private readonly TimeProvider _clock;

    public PreprintAdapter(string key, SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock)
    {
        if (key is not (ExploreSources.BioRxivKey or ExploreSources.MedRxivKey))
            throw new ArgumentException($"'{key}' isn't a preprint server.", nameof(key));
        Key = key;
        _http = http;
        _options = options;
        _clock = clock;
    }

    public string Key { get; }

    public static string LabelOf(string key) => key == ExploreSources.MedRxivKey ? "medRxiv" : "bioRxiv";

    /// <summary>bioRxiv categories outside Biostox's topics: behaviour, evolution, fossils, zoology and teaching.</summary>
    private static readonly HashSet<string> BioRxivExclusions = new(
    [
        "animal behavior and cognition", "evolutionary biology", "paleontology", "scientific communication and education", "zoology"
    ], StringComparer.OrdinalIgnoreCase);

    /// <summary>medRxiv categories about health services, policy and education rather than products or biology.</summary>
    private static readonly HashSet<string> MedRxivExclusions = new(
    [
        "health economics", "health informatics", "health policy", "health systems and quality improvement", "medical education",
        "medical ethics", "nursing", "primary care research", "public and global health", "sports medicine"
    ], StringComparer.OrdinalIgnoreCase);

    /// <summary>The server's categories that are left out, as it names them.</summary>
    public static IReadOnlySet<string> Excluded(string key) => key == ExploreSources.MedRxivKey ? MedRxivExclusions : BioRxivExclusions;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var sources = _options.Value.Sources;
        var baseUrl = (Key == ExploreSources.MedRxivKey ? sources.MedRxiv : sources.BioRxiv).BaseUrl;
        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        var window = AwardWindow.Read(cursor) is { Part: 0 } stored ? stored.Within(today) : AwardWindow.Starting(today.AddDays(-BackfillDays));
        var body = await _http.GetAsync(Key, LabelOf(Key), Url(baseUrl, Key, window, today), "application/json", cancellationToken);
        return Parse(body, Key, window, today, Excluded(Key));
    }

    public static string Url(string baseUrl, string key, AwardWindow window, DateOnly today) =>
        $"{baseUrl.TrimEnd('/')}/details/{key}/{SourceJson.Iso(window.From)}/{SourceJson.Iso(window.End(today))}/{window.Offset}/json";

    public static SourcePage Parse(string body, string key, AwardWindow window, DateOnly today, IReadOnlySet<string> excluded)
    {
        var label = LabelOf(key);
        using var document = SourceJson.Parse(body, label);
        var root = document.RootElement;
        var message = root.Items("messages").FirstOrDefault();
        if (message.ValueKind != JsonValueKind.Object)
            throw new SourceFetchException("invalid-response", $"{label} answered without a status message.");
        var status = message.Text("status");
        var collection = root.Get("collection") is { ValueKind: JsonValueKind.Array } items ? items : (JsonElement?)null;
        if (status != "ok" || collection is null)
        {
            // An interval without posts answers "no posts found" and no collection: an empty window.
            if (status is not null && status.Contains("no posts found", StringComparison.OrdinalIgnoreCase))
                return window.Next([], 0, 0, int.MaxValue, 1, today, OverlapDays);
            throw new SourceFetchException("source-error", $"{label} answered {StoredText.Cut(status ?? "without a collection", 120)}.");
        }
        var total = message.Number("total") ?? collection.Value.GetArrayLength();
        var latest = today.AddDays(SourceJson.MaxDaysAhead);
        var drafts = new List<DevelopmentDraft>();
        var skipped = 0;
        foreach (var preprint in collection.Value.EnumerateArray())
        {
            if (preprint.Text("category") is { } category && excluded.Contains(category))
                continue;
            if (SourceJson.Record(() => Draft(preprint, key, latest)) is { } draft)
                drafts.Add(draft);
            else
                skipped++;
        }
        var page = window.Next(drafts, collection.Value.GetArrayLength(), (int)Math.Min(total, int.MaxValue), int.MaxValue, 1, today, OverlapDays);
        return page with { Skipped = skipped };
    }

    private static DevelopmentDraft? Draft(JsonElement preprint, string key, DateOnly latest)
    {
        var label = LabelOf(key);
        var doi = preprint.Text("doi");
        var title = preprint.Text("title");
        var date = SourceJson.Date(preprint.Text("date"));
        var version = preprint.Text("version");
        if (doi is null || !IsDoi(doi) || title is null || date is null || date > latest || version is null || !version.All(char.IsAsciiDigit)
            || version.Length is 0 or > 3)
            return null;
        var category = preprint.Text("category");
        var type = preprint.Text("type");
        var institution = preprint.Text("author_corresponding_institution");
        var published = preprint.Text("published") is { } p && p != "NA" && IsDoi(p) ? p : null;

        var facts = new JsonObject();
        SourceJson.Set(facts, DevelopmentFacts.Doi, doi);
        SourceJson.Set(facts, DevelopmentFacts.Version, version);
        SourceJson.Set(facts, DevelopmentFacts.PostedDate, SourceJson.Iso(date.Value));
        SourceJson.Set(facts, DevelopmentFacts.Category, category);
        SourceJson.Set(facts, DevelopmentFacts.PreprintType, type);
        SourceJson.Set(facts, DevelopmentFacts.PreprintLicense, preprint.Text("license"));
        SourceJson.Set(facts, DevelopmentFacts.PublishedDoi, published);
        SourceJson.Set(facts, DevelopmentFacts.Institution, institution);

        var summary = $"{label} lists this preprint, version {version} posted {SourceJson.Iso(date.Value)}" +
                      (category is null ? "" : $" in {category}") +
                      (institution is null ? "" : $", with the corresponding author at {institution}") + ". " +
                      (published is null ? "" : $"A journal version is linked (doi:{published}). ") +
                      "A preprint has not been peer reviewed.";
        return new DevelopmentDraft(
            DevelopmentIds.Preprint(key, doi), DevelopmentKind.Preprint, title, summary,
            $"https://www.{key}.org/content/{doi}v{version}", label, key, doi, date.Value, facts,
            new DraftEvidence(summary, "EditorialSummary", "doi; version; date; category; author_corresponding_institution; published; title"),
            License,
            institution is null ? [] : [new DraftSubject(SubjectKind.Organization, institution, "Corresponding author's institution")],
            []);
    }

    public const string License =
        "Selected metadata (DOI, title, version, date, category, type, licence code and the corresponding author's institution) " +
        "with a Biostox-written summary. No abstract, author list or full text is kept; each preprint's own licence, stated " +
        "on the record, governs reuse of its content.";

    /// <summary>A DOI such as <c>10.64898/2026.11.28.768704</c>: the 10. prefix, a slash, and a suffix of letters, digits and <c>.-_</c>.</summary>
    private static bool IsDoi(string doi)
    {
        var slash = doi.IndexOf('/');
        return doi.Length <= 120 && doi.StartsWith("10.", StringComparison.Ordinal) && slash > 3 && slash < doi.Length - 1
               && doi[3..slash].All(c => char.IsAsciiDigit(c) || c == '.')
               && doi[(slash + 1)..].All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
    }
}
