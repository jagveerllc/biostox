using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Follows;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary>
/// <c>upcoming_readouts</c>: the calendar of clinical studies across companies: due to read out soon, overdue, waiting for
/// results or stopped, by primary completion date (else completion date), and the FDA's own dates: within Explore's filters, and only what the
/// caller follows or watches when they ask (<see cref="GetReadouts"/>).
/// </summary>
public sealed class UpcomingReadoutsTool(ToolServices services) : BiostoxTool<UpcomingReadoutsTool.Input>(services)
{
    public sealed record Input(bool Following = false, ReadoutList List = ReadoutList.Upcoming, int Days = GetReadouts.DefaultDays, int Limit = DefaultLimit) : ExploreFilters;

    public const int DefaultLimit = 25;
    public const int MaxLimit = 50;

    private static readonly JsonElement InputJson = Root(Obj(
        [
            .. ToolFilters.Properties().Where(p => p.Name is not ("since" or "kinds")),
            Opt("following", Bool("Only what matches one of your follows in this workspace (a company, structure, domain, subject or followed view) or you watch")),
            Opt("list", OneOf(ToolShapes.Names<ReadoutList>(),
                "Upcoming (the default): active, and due ahead. Overdue: active, though the estimated date has passed. " +
                "AwaitingResults: the date was reached and the registry has no results. Stopped: terminated, suspended or withdrawn. " +
                "FdaDates: ahead, when the FDA is to decide on an application, as the company states it, or its advisory committee meets; study doesn't apply")),
            Opt("days", Int(1, GetReadouts.MaxDays,
                $"How many days ahead for Upcoming and FdaDates, or back from today for the other lists (default {GetReadouts.DefaultDays}; 366 for a year)")),
            Opt("limit", Int(1, MaxLimit, $"At most this many (default {DefaultLimit})"))
        ]));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("from", Str("The first day included (today, UTC, for Upcoming and FdaDates), as YYYY-MM-DD")),
        Req("until", Str("The last day included (today, UTC, for the other lists), as YYYY-MM-DD")),
        Req("following", Bool("Only what you follow or watch")),
        Req("followCount", OrNull(Count("With following: how many follows were matched (0: you follow nothing here)"))),
        Req("total", Count("Everything of the list in the window that the filters match, listed or not")),
        Req("items", List(Obj(
            Req("id", Str("A development id, for get_development")),
            Req("appUrl", Str("Open the record in this workspace")),
            Req("title", Str()),
            Req("due", Str("The primary completion date (else the completion date) as the registry gives it, or the FDA's date: 2027-03 or 2027-03-31")),
            Req("dueIs", OneOf(["primary completion", "completion", .. ToolShapes.FdaEvents])),
            Req("dueType", OrNull(Str("ESTIMATED or ACTUAL, for a primary completion date; CHANGED when the FDA moved a meeting to a day that only its notice has"))),
            Req("stage", OrNull(Str("A study's furthest phase as the registry codes it, or NA"))),
            Req("status", OrNull(Str("A study's overall status in the registry"))),
            Req("stoppedAt", OrNull(Timestamp("In Stopped: when Biostox saw that the study had stopped"))),
            Req("whyStopped", OrNull(Str("Why a study stopped, in the sponsor's words"))),
            Req("interventions", List(Str())),
            Req("conditions", List(Str())),
            Req("enrollment", OrNull(Count())),
            Req("companies", List(Str("A market symbol, for get_company"))),
            Req("matchedFollows", List(Str("A follow's label")))), maxItems: MaxLimit)),
        Req("truncated", Bool("The list has more in the window than was listed, or a text field was cut"))));

    public override string Name => "upcoming_readouts";
    public override string Title => "Find studies due to complete";
    protected override string About =>
        "Lists active clinical studies (recruiting, not yet recruiting, active or enrolling by invitation) due to read out " +
        "in the next days, soonest first: by primary completion date, the usual moment results are read out, else the " +
        "completion date. Other lists hold studies that are overdue, waiting for results or stopped, newest first. Filters are Explore's (company, structure, words, domains, subject, place); following limits " +
        "it to what you follow or watch here. FdaDates lists the FDA's own dates instead: decisions it owes by a target date (PDUFA), which companies " +
        "state in their SEC filings, and advisory committee meetings. Study dates are what ClinicalTrials.gov last said, often estimates, and studies " +
        "first registered before the instance began ingesting may be missing.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var result = await Services.Mediator.Send(new GetReadouts(caller.Sub, caller.WorkspaceSlug, input, input.Following, input.List, input.Days, Limit: input.Limit), cancellationToken);
        var clip = new TextClipper();
        var items = result.Items.Select(r => ToItem(r, clip, caller.WorkspaceSlug)).ToList();
        return FitList(items, MaxLimit, (shown, cut) =>
        {
            var truncated = cut || result.NextCursor is not null || clip.Cut;
            var structured = new
            {
                From = Day(result.From), Until = Day(result.Until), result.Following, result.FollowCount, result.Total, Items = shown, Truncated = truncated
            };
            return new ToolOutput(structured, Text(input.List, result, shown), truncated);
        });
    }

    private sealed record Item(string Id, string AppUrl, string Title, string Due, string DueIs, string? DueType, string? Stage, string? Status,
        DateTimeOffset? StoppedAt, string? WhyStopped,
        IReadOnlyList<string> Interventions, IReadOnlyList<string> Conditions, int? Enrollment, IReadOnlyList<string> Companies,
        IReadOnlyList<string> MatchedFollows)
    {
        /// <summary>Who runs the study, also without a market symbol. Only in the text, so that the tool's schema stays as assistants know it.</summary>
        [JsonIgnore]
        public string? Sponsor { get; init; }
    }

    private Item ToItem(ReadoutView r, TextClipper clip, string slug)
    {
        var following = r.Following.Select(f => clip.Clip(f, 120)).ToList();
        if (r.FdaDate is { } fda)
            return new Item(fda.Id, ToolText.DevelopmentLink(Services.App, slug, fda.Id), clip.Clip(fda.Title), fda.Due, ToolShapes.FdaEvent(fda),
                fda.DateChanged ? "CHANGED" : null, null, null, null, null, fda.Drug is { } drug ? [clip.Clip(drug, 200)] : [], [], null, r.Companies, following);
        var s = r.Study!;
        var primary = s.PrimaryCompletionDate is not null;
        return new Item(s.Id, ToolText.DevelopmentLink(Services.App, slug, s.Id), clip.Clip(s.Title), (primary ? s.PrimaryCompletionDate : s.CompletionDate) ?? "",
            primary ? "primary completion" : "completion", primary ? s.PrimaryCompletionDateType : null, s.Stage, s.Status,
            r.StoppedAt, clip.ClipOrNull(s.WhyStopped),
            clip.ClipAll(s.Interventions, 200), clip.ClipAll(s.Conditions, 200), s.Enrollment, r.Companies,
            following) { Sponsor = s.Sponsor };
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Text(ReadoutList list, ReadoutsResult result, IReadOnlyList<Item> items)
    {
        var text = new StringBuilder();
        var scope = result.Following ? "that you follow or watch, " : "";
        var (what, order) = list switch
        {
            ReadoutList.Overdue => ("are active though their estimated date passed", "newest first"),
            ReadoutList.AwaitingResults => ("reached their date and have no results in the registry", "newest first"),
            ReadoutList.Stopped => ("were seen to stop", "newest first"),
            ReadoutList.FdaDates => ("the FDA has", "soonest first"),
            _ => ("are due to read out", "soonest first")
        };
        if (result.Following && result.FollowCount == 0)
            return "You follow nothing in this workspace yet, so nothing matches. Follow a company, structure or domain, or watch a study.";
        if (items.Count == 0)
            return $"No {(list == ReadoutList.FdaDates ? "dates" : "studies")} {scope}{what} from {Day(result.From)} to {Day(result.Until)}.";
        text.Append(CultureInfo.InvariantCulture,
            $"{items.Count} of {result.Total} {(list == ReadoutList.FdaDates ? "dates" : "studies")} {scope}that {what} from {Day(result.From)} to {Day(result.Until)}, {order}:\n");
        foreach (var i in items)
        {
            var parts = new List<string> { $"{i.Due} {i.DueIs}{(i.DueType is { } type ? $" ({type.ToLowerInvariant()})" : "")}" };
            if (i.Stage is { } stage)
                parts.AddRange([stage, i.Status ?? "status unknown"]);
            parts.Add(ToolText.Inline(i.Title, 160));
            if (i.StoppedAt is { } stopped)
                parts.Add($"stopped, seen {ToolShapes.Time(stopped)}");
            if (i.WhyStopped is { } why)
                parts.Add("why it stopped: " + ToolText.Inline(why, 200));
            if (i.Sponsor is { } sponsor)
                parts.Add("sponsor: " + ToolText.Inline(sponsor, 120));
            if (i.Companies.Count > 0)
                parts.Add("companies: " + string.Join(", ", i.Companies));
            if (i.Interventions.Count > 0)
                parts.Add("interventions: " + ToolText.Inline(string.Join("; ", i.Interventions), 200));
            if (i.Conditions.Count > 0)
                parts.Add("conditions: " + ToolText.Inline(string.Join("; ", i.Conditions), 200));
            if (i.MatchedFollows.Count > 0)
                parts.Add("you follow: " + ToolText.Inline(string.Join("; ", i.MatchedFollows), 200));
            parts.Add($"id `{i.Id}`");
            parts.Add(i.AppUrl);
            text.Append("- ").Append(string.Join(" · ", parts)).Append('\n');
        }
        return text.ToString();
    }
}
