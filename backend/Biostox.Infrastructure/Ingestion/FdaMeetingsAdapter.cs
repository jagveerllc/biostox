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
/// The FDA's advisory committee meetings, from its notices in the Federal Register (keyless API). There are about 45 a year,
/// so every run reads the whole window in one request, oldest first, and a later notice changes the meeting that it amends
/// (same docket and committee). An amendment often says only that the date changed, and then the meeting says so too.
/// </summary>
public sealed partial class FdaMeetingsAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock) : ISourceAdapter
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    /// <summary>How far back every run reads.</summary>
    public const int BackfillDays = 365;

    public const string Label = "Federal Register";
    public const string Publisher = "U.S. Food and Drug Administration";

    private const string License =
        "Notices in the Federal Register are works of the U.S. government and in the public domain. Biostox keeps the notice's number, " +
        "committee, topic, date and docket and links to it.";

    private const int PageSize = 1000;

    public string Key => ExploreSources.FdaMeetingsKey;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var settings = options.Value.Sources.FdaMeetings;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var body = await http.GetAsync(Key, Label, Url(settings.BaseUrl, today.AddDays(-BackfillDays)), "application/json", cancellationToken);
        return new SourcePage(Parse(body, today, out var skipped), SourceCursor.Start, Done: true, skipped);
    }

    internal static string Url(string baseUrl, DateOnly from) => $"{baseUrl.TrimEnd('/')}/documents.json?" + string.Join('&',
        new (string Name, string Value)[]
        {
            ("conditions[agencies][]", "food-and-drug-administration"), ("conditions[type][]", "NOTICE"),
            ("conditions[term]", "\"advisory committee\" meeting"), ("conditions[publication_date][gte]", SourceJson.Iso(from)),
            ("fields[]", "document_number"), ("fields[]", "title"), ("fields[]", "abstract"), ("fields[]", "dates"),
            ("fields[]", "publication_date"), ("fields[]", "html_url"), ("fields[]", "docket_ids"),
            ("order", "oldest"), ("per_page", PageSize.ToString(System.Globalization.CultureInfo.InvariantCulture))
        }.Select(p => $"{Uri.EscapeDataString(p.Name)}={Uri.EscapeDataString(p.Value)}"));

    internal static List<DevelopmentDraft> Parse(string body, DateOnly today, out int skipped)
    {
        using var document = SourceJson.Parse(body, Label);
        if (document.RootElement.Get("results") is not { ValueKind: JsonValueKind.Array } && document.RootElement.Number("count") is not 0)
            throw new SourceFetchException("invalid-response", $"{Label} answered without a list of documents.");
        var meetings = new Dictionary<string, Meeting>(StringComparer.OrdinalIgnoreCase);
        skipped = 0;
        foreach (var notice in document.RootElement.Items("results").OrderBy(n => n.Text("publication_date"), StringComparer.Ordinal))
        {
            // One notice that can't be read never fails the page.
            if (!SourceJson.TryRead(() => Read(notice, today, meetings)))
                skipped++;
        }
        var drafts = meetings.Values.OrderBy(m => m.Number, StringComparer.Ordinal).Select(m => SourceJson.Record(() => Draft(m))).OfType<DevelopmentDraft>().ToList();
        skipped += meetings.Count - drafts.Count;
        return drafts;
    }

    /// <summary>Adds the meeting that a notice announces, or changes the one it amends. False for a notice of a meeting that lacks something.</summary>
    private static bool Read(JsonElement notice, DateOnly today, Dictionary<string, Meeting> meetings)
    {
        var title = notice.Text("title") ?? "";
        if (title.Split(';', 2) is not [var who, var rest] || !Committee().IsMatch(who) || !MeetingNotice().IsMatch(rest) || OutOfScope().IsMatch(title))
            return true;
        // "The Pediatric Advisory Committee (PAC)": without the article and the short form.
        var committee = (who.StartsWith("The ", StringComparison.OrdinalIgnoreCase) ? who[4..] : who).Split('(')[0].Trim();
        var docket = Docket().Match(string.Join(' ', notice.Texts("docket_ids"))).Value;
        var key = $"{docket}|{committee}";
        var date = DecisionDateText.FirstDate(notice.Text("dates") ?? "");
        var amends = notice.Text("abstract") is { } text && Amendment().IsMatch(text);
        if (SourceJson.Date(notice.Text("publication_date")) is not { } published || published > today.AddDays(SourceJson.MaxDaysAhead)
            || notice.Text("html_url") is not { } url || notice.Text("document_number") is not { } number)
            return false;
        if (amends)
        {
            // Only a change of the date is news; an amended address or procedure isn't.
            if (meetings.TryGetValue(key, out var amended) && (date is not null || notice.Text("abstract")!.Contains("DATES", StringComparison.Ordinal)))
                meetings[key] = amended with { Date = date ?? amended.Date, Changed = date is null, Published = published, Url = url, Latest = number };
            return true;
        }
        if (date is null)
            return false;
        // A committee that meets twice under one docket has two meetings; an amendment changes the newer one.
        if (meetings.Remove(key, out var before))
            meetings[$"{key}|{before.Number}"] = before;
        meetings[key] = new Meeting(number, committee, Topic(rest), docket, date.Value, published, url, number);
        return true;
    }

    private static DevelopmentDraft Draft(Meeting meeting)
    {
        var facts = new JsonObject();
        SourceJson.Set(facts, DevelopmentFacts.FdaEvent, FdaDates.Meeting);
        SourceJson.Set(facts, DevelopmentFacts.DueDate, SourceJson.Iso(meeting.Date));
        SourceJson.Set(facts, DevelopmentFacts.Status, meeting.Changed ? FdaDates.DateChanged : FdaDates.Expected);
        SourceJson.Set(facts, DevelopmentFacts.Committee, meeting.Committee);
        SourceJson.Set(facts, DevelopmentFacts.Topic, meeting.Topic);
        SourceJson.Set(facts, DevelopmentFacts.Docket, meeting.Docket);

        var about = meeting.Topic is null ? "" : $" about {meeting.Topic}";
        var summary = meeting.Changed
            ? $"The FDA changed the date of the {meeting.Committee}'s meeting{about}, which was to be on {SourceJson.Iso(meeting.Date)}. The notice has the new date."
            : $"The FDA's {meeting.Committee} meets on {SourceJson.Iso(meeting.Date)}{about}.";
        var sponsor = meeting.Topic is null ? null : Sponsor().Match(meeting.Topic) is { Success: true } s ? s.Groups["name"].Value.Trim() : null;
        return new DevelopmentDraft(
            DevelopmentIds.FdaMeeting(meeting.Number), DevelopmentKind.FdaDate,
            meeting.Topic is null ? $"{meeting.Committee} meeting" : $"{meeting.Committee}: {meeting.Topic}",
            summary, meeting.Url, Publisher, ExploreSources.FdaMeetingsKey, meeting.Number, meeting.Published, facts,
            new DraftEvidence(summary, "EditorialSummary", $"Federal Register {meeting.Latest}: title; dates; abstract"), License,
            sponsor is null ? [] : [new DraftSubject(SubjectKind.Organization, sponsor, "Applicant")], []);
    }

    /// <summary>What the committee meets about: the end of the notice's title, after the parts that every notice has.</summary>
    private static string? Topic(string rest)
    {
        var topic = Boilerplate().Replace(rest, "").Trim(' ', ';', '-', '–', '—');
        return topic.Length == 0 ? null : topic;
    }

    private sealed record Meeting(string Number, string Committee, string? Topic, string Docket, DateOnly Date, DateOnly Published, string Url, string Latest,
        bool Changed = false);

    // SourceJson.Text leaves one space where a source has more, so these look for a single one.
    [GeneratedRegex(@"\bAdvisory Committees?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Committee();

    [GeneratedRegex(@"\b(?:Notice of (?:Joint )?Meeting|Amendment of Notice)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MeetingNotice();

    [GeneratedRegex(@"\b(?:Tobacco|Nominations?|Renewal|Charter)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OutOfScope();

    [GeneratedRegex(@"\bamendment (?:to|of) the notice\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Amendment();

    [GeneratedRegex(@"FDA-\d{4}-[A-Z]-\d+")]
    private static partial Regex Docket();

    [GeneratedRegex(@"\b(?:Notice of (?:Joint )?Meeting|Amendment of Notice|Establishment of (?:a )?Public Docket|Request for Comments)\b[\s;:–—-]*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Boilerplate();

    [GeneratedRegex(@"\b(?:From|Sponsored By|Manufactured By|Submitted By) (?<name>\P{L}*\p{L}.*?)(?= for |$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Sponsor();
}
