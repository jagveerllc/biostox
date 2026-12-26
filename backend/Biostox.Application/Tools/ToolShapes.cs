using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary>The schema of Explore's filters (<see cref="ExploreFilters"/>) as tools take them.</summary>
public static class ToolFilters
{
    /// <summary>The filter properties, each optional.</summary>
    public static Property[] Properties() =>
    [
        Opt("structure", Str("A structure id from list_structures, such as heart or cell-energy", maxLength: 120)),
        Opt("q", Str("Words to find in titles, summaries and names (web-search syntax: \"a phrase\", or, -word)",
            maxLength: ExploreFilterRules.MaxQueryLength)),
        Opt("domains", List(Str(maxLength: 100), maxItems: ExploreFilterRules.MaxDomains,
            description: "Domain ids from list_structures, such as biopharma; a development in any of them matches")),
        Opt("kinds", List(OneOf(RecordKinds.All.Select(k => k.Id).ToList(), "A record kind"), maxItems: ExploreFilterRules.MaxKinds,
            description: "Record kinds; a development of any of them matches (Approval for FDA approvals, Preprint for preprints, Filing for SEC filings)")),
        Opt("study", List(Str(maxLength: 40), maxItems: StudyFilters.Max,
            description: $"Narrows to clinical studies: any value within a group, all groups together. {StudyFilters.ByGroupText}")),
        Opt("company", Str("A market symbol from list_companies, such as MRNA", maxLength: 12)),
        Opt("subject", Str("A subject id from search_subjects", maxLength: 60)),
        Opt("with", Str("Another subject id, for developments that name both, such as a drug and a condition", maxLength: 60)),
        Opt("place", Str("A place key from list_places (latitude,longitude to 4 decimal places)", maxLength: 30)),
        Opt("since", OneOf(ExploreFilterRules.SinceValues,
            "The time window by event date (registration, award or publication): 30d, 90d, 1y or all (when left out)"))
    ];

    /// <summary>The filters as one optional object property named <c>filters</c>.</summary>
    public static Property Optional() => Opt("filters", Obj("Explore's filters; every one is optional", Properties()));
}

/// <summary>A result card as tools show it (with clipped text and a link to Biostox).</summary>
public sealed record ToolCard(
    string Id,
    DevelopmentKind Kind,
    string Title,
    DateOnly Date,
    string Publisher,
    string Summary,
    IReadOnlyList<string> Domains,
    IReadOnlyList<string> StructureIds,
    int PlaceCount,
    IReadOnlyList<string> Companies,
    bool Enriched,
    string Url)
{
    public static ToolCard From(ExploreCard card, string url, TextClipper clip) => new(
        card.Id, card.Kind, clip.Clip(card.Title), card.Date, clip.Clip(card.Publisher), clip.Clip(card.Summary), card.Domains,
        card.StructureIds, card.PlaceCount, card.Companies, card.Enriched, url);
}

/// <summary>The schemas of the shapes several tools return, and their one-line Markdown.</summary>
public static class ToolShapes
{
    public const string DateDescription = "yyyy-MM-dd";

    public static JsonObject CardProperties(params Property[] more) => Obj(
        [
            Req("id", Str("The development's id, for get_development")),
            Req("kind", OneOf(Names<DevelopmentKind>())),
            Req("title", Str()),
            Req("date", Str(DateDescription)),
            Req("publisher", Str()),
            Req("summary", Str()),
            Req("domains", List(Str())),
            Req("structureIds", List(Str())),
            Req("placeCount", Count()),
            Req("companies", List(Str(), description: "Market symbols")),
            Req("enriched", Bool("Has an AI-written enrichment")),
            Req("url", Str("The development's page in Biostox")),
            .. more
        ]);

    public static JsonObject Card() => CardProperties();

    /// <summary>A tracked fact's change: which fact, its values before and after as text, and when Biostox saw it.</summary>
    public static JsonObject Change() => Obj(
        Req("field", Str("The fact: status, phases, enrollment, primaryCompletionDate, completionDate, hasResults, amount, endDate, version or publishedDoi")),
        Req("before", OrNull(Str())),
        Req("after", OrNull(Str())),
        Req("detectedAt", Timestamp("When Biostox saw the change")));

    public static DevelopmentChangeView Clip(DevelopmentChangeView change, TextClipper clip) =>
        change with { Before = clip.ClipOrNull(change.Before), After = clip.ClipOrNull(change.After) };

    /// <summary>A change as one Markdown list line.</summary>
    public static string ChangeLine(DevelopmentChangeView change) =>
        $"- {Time(change.DetectedAt)} · {change.Field}: {ToolText.Inline(change.Before ?? "(none)", 120)} → {ToolText.Inline(change.After ?? "(none)", 120)}\n";

    /// <summary>What the FDA does on a day, as tools say it.</summary>
    public static readonly string[] FdaEvents = ["FDA decision", "FDA advisory committee meeting"];

    public static string FdaEvent(FdaDateView date) => FdaEvents[date.Event == FdaDates.Meeting ? 1 : 0];

    public static string[] Names<T>() where T : struct, Enum => Enum.GetNames<T>();

    /// <summary>A card as one numbered Markdown item: title, kind, date, publisher and id, then its summary.</summary>
    public static void AppendCard(StringBuilder text, int number, ToolCard card, string? extra = null)
    {
        text.Append(CultureInfo.InvariantCulture, $"{number}. **{ToolText.Inline(card.Title)}** · {card.Kind} · {Date(card.Date)} · ")
            .Append(ToolText.Inline(card.Publisher, 120))
            .Append(CultureInfo.InvariantCulture, $" · id `{card.Id}`");
        if (extra is not null)
            text.Append(" · ").Append(extra);
        text.Append('\n');
        if (card.Summary.Length > 0)
            text.Append("   ").Append(ToolText.Inline(card.Summary, 280)).Append('\n');
    }

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset? at) =>
        at is { } value ? value.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) : "never";

    /// <summary>The Markdown line that continues a list.</summary>
    public static void AppendNext(StringBuilder text, string? cursor, bool truncated)
    {
        if (cursor is not null)
            text.Append(CultureInfo.InvariantCulture, $"\nMore follow: pass cursor \"{cursor}\".\n");
        else if (truncated)
            text.Append("\nSome were left out to keep this answer short; narrow the request to see them.\n");
    }
}
