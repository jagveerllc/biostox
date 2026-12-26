using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Application.Follows;
using Biostox.Application.Markets;
using Biostox.Application.Programs;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary>The tools of assistants outside Biostox. Only an Accounts connection may review or share, never an API key.</summary>
public abstract class ResearchTool<T>(ToolServices services) : BiostoxTool<T>(services) where T : class
{
    public override ToolScope Scope => ToolScope.Read;
    public override IReadOnlyList<ToolClient> Clients => [ToolClient.ApiKey, ToolClient.Connection];

    protected string Link(ToolCaller caller, string path) =>
        $"{Services.App.PublicUrl}/w/{Uri.EscapeDataString(caller.WorkspaceSlug)}/{path}";

    // list_structures uses the taxonomy ID bioprocess. Explore links and saved views use production.
    protected static IEnumerable<string> LensNames => SavedViewRules.Lenses.Append("bioprocess");
    protected static string UrlLens(string lens) => lens == "bioprocess" ? "production" : lens;

    /// <summary>Without a lens it opens Network, which lists every match. The default lens lists only its own.</summary>
    protected string ExploreLink(ToolCaller caller, string? lens, ExploreFilters filters) =>
        Services.App.PublicUrl + ExploreUrl.Path(caller.WorkspaceSlug, lens ?? ExploreTaxonomy.Network, filters);
}

public sealed class ListProgramsTool(ToolServices services) : ResearchTool<ListProgramsTool.Input>(services)
{
    public sealed record Input(string? Q);
    public override string Name => "list_programs";
    public override string Title => "Find reviewed programs";
    protected override string About =>
        "Find reviewed programs by name, alias, organization or application. This curated subset excludes unreviewed programs. Use get_program to trace evidence.";
    public override JsonElement InputSchema => Schema;
    public override JsonElement OutputSchema => Output;
    private static readonly JsonElement Schema = Root(Obj(Opt("q", Str(maxLength: 120))));
    private static readonly JsonElement Output = Root(Obj(Req("programs", List(AnyObj("Program ID, name, aliases, applications, organizations, evidence count and link"))),
        Req("truncated", Bool())));

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken ct)
    {
        var result = await Services.Mediator.Send(new ListPrograms(caller.Sub, caller.WorkspaceSlug), ct);
        var programs = result.Where(p => string.IsNullOrWhiteSpace(input.Q) ||
            p.Aliases.Concat(p.Applications).Concat(p.Organizations).Append(p.Name).Append(p.Category)
                .Any(text => text.Contains(input.Q.Trim(), StringComparison.OrdinalIgnoreCase)))
            .Select(p => new
            {
                p.Id, p.Name, p.Category, p.Aliases, p.Applications, p.Organizations, p.EvidenceCount,
                AppUrl = Link(caller, "programs/" + Uri.EscapeDataString(p.Id))
            }).ToList();
        return FitList(programs, 50, (shown, cut) => new ToolOutput(new { Programs = shown, Truncated = cut },
            $"{shown.Count} of {programs.Count} reviewed programs.\n" + string.Join("\n", shown.Select(p =>
                $"- {ToolText.Inline(p.Name)} ({p.Id}), {p.EvidenceCount} evidence records · {p.AppUrl}"))));
    }
}

public sealed class GetProgramTool(ToolServices services) : ResearchTool<GetProgramTool.Input>(services)
{
    public sealed record Input(string Id);
    public override string Name => "get_program";
    public override string Title => "Trace program evidence";
    protected override string About =>
        "Trace one reviewed program to original references, the evidence timeline and linked Biostox records. Check dates and party roles before attributing evidence.";
    public override JsonElement InputSchema => Schema;
    public override JsonElement OutputSchema => Output;
    private static readonly JsonElement Schema = Root(Obj(Req("id", Str("Program ID from list_programs", maxLength: 120, minLength: 1))));
    private static readonly JsonElement Output = Root(Obj(Req("program", AnyObj()), Req("reviewedOn", Str()),
        Req("references", List(Obj(Req("label", Str()), Req("url", Str())))), Req("timeline", List(AnyObj("Publisher, source URL, event date, role, parties and linked development"))),
        Req("appUrl", Str()), Req("truncated", Bool())));

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken ct)
    {
        var data = await Services.Mediator.Send(new GetProgram(caller.Sub, caller.WorkspaceSlug, input.Id), ct);
        var appUrl = Link(caller, "programs/" + Uri.EscapeDataString(data.Program.Id));
        var clip = new TextClipper();
        var timeline = data.Timeline.Select(e => new
        {
            e.Role, e.Application, e.Date, Title = clip.Clip(e.Title), Publisher = clip.Clip(e.Publisher), e.Url, e.DevelopmentId,
            AppUrl = e.DevelopmentId is null ? null : ToolText.DevelopmentLink(Services.App, caller.WorkspaceSlug, e.DevelopmentId),
            Parties = e.Parties.Take(12).Select(p => new { Name = clip.Clip(p.Name), p.Role }).ToList(),
            PartiesTruncated = e.Parties.Count > 12, e.OpenAlexId, e.Study?.Status, e.Study?.Stage
        }).ToList();
        return FitList(timeline, 60, (shown, cut) => new ToolOutput(new
        {
            data.Program, data.ReviewedOn, data.References, Timeline = shown, AppUrl = appUrl, Truncated = cut || clip.Cut
        }, $"{ToolText.Inline(data.Program.Name)}, reviewed {data.ReviewedOn:yyyy-MM-dd} · {appUrl}\n" +
            string.Join("\n", data.References.Select(r => $"{ToolText.Inline(r.Label)} · {r.Url}")) + "\n" +
            string.Join("\n", shown.Select(e => $"- {e.Date} {ToolText.Inline(e.Title)} ({ToolText.Inline(e.Publisher)}) · {e.Url}")),
            cut || clip.Cut));
    }
}

public sealed class ExploreMetricsTool(ToolServices services) : ResearchTool<ExploreMetricsTool.Input>(services)
{
    public sealed record Input(string Lens, ExploreFilters? Filters, int? Limit);
    public override string Name => "explore_metrics";
    public override string Title => "Compare research activity";
    protected override string About =>
        "Compare activity, changes over time and funding across an Explore lens or domains by event date. Use the summary for totals as groups overlap. " +
        "Prior and recent cover equal days at the ends of the window. NIH amounts and NSF estimated totals are separate. Missing amounts are null.";
    public override JsonElement InputSchema => Schema;
    public override JsonElement OutputSchema => Output;
    private static readonly JsonElement Schema = Root(Obj(
        Req("lens", OneOf(LensNames.Append("domains"))), ToolFilters.Optional(), Opt("limit", Int(1, 50, "Top groups to show, default 20"))));
    private static readonly JsonElement Output = Root(Obj(
        Req("lens", Str()), Req("from", OrNull(Str())), Req("through", OrNull(Str())), Req("summary", OrNull(AnyObj())),
        Req("values", List(AnyObj("Groups ranked by activity, then key"))), Req("periods", List(AnyObj("Period start, end and independent aggregate"))),
        Req("appUrl", Str()), Req("truncated", Bool())));

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken ct)
    {
        var filters = input.Filters ?? new ExploreFilters();
        var result = await Services.Mediator.Send(new QueryExploreMetrics(caller.Sub, caller.WorkspaceSlug,
            input.Lens == "production" ? "bioprocess" : input.Lens, filters), ct);
        var appUrl = ExploreLink(caller, input.Lens == "domains" ? null : UrlLens(input.Lens), filters);
        var values = (result.Full?.Values ?? []).OrderByDescending(v => v.Activity).ThenBy(v => v.Key, StringComparer.Ordinal)
            .Select(v => new
            {
                v.Key, Label = v.Label ?? ExploreTaxonomy.Structures.FirstOrDefault(s => s.Id == v.Key)?.Label ??
                    ExploreTaxonomy.Domains.FirstOrDefault(d => d.Id == v.Key)?.Name ?? v.Key,
                v.Activity, v.Companies, v.Linked, v.Prior, v.Recent, v.Awards,
                v.NihAwards, v.NihReported, v.NihUsd, v.NsfAwards, v.NsfReported, v.NsfUsd
            }).ToList();
        var periods = result.Periods.Select(p => new { p.From, p.Through, p.Summary }).ToList();
        return FitList(values, input.Limit ?? 20, (shown, cut) => new ToolOutput(new
        {
            input.Lens, result.Full?.From, result.Full?.Through, result.Full?.Summary, Values = shown,
            Periods = periods, AppUrl = appUrl, Truncated = result.Truncated || cut
        }, $"{result.Full?.Summary.Activity ?? 0} matching records · {appUrl}\nGroups may overlap.\n" +
            string.Join("\n", shown.Select(v => $"- {ToolText.Inline(v.Label)} · {v.Activity} records, {v.Companies} companies, {v.Awards} awards")),
            result.Truncated || cut));
    }
}

public sealed class CompareCompaniesTool(ToolServices services) : ResearchTool<CompareCompaniesTool.Input>(services)
{
    public sealed record Input(IReadOnlyList<string> Symbols);
    public override string Name => "compare_companies";
    public override string Title => "Compare company pipelines and SEC figures";
    protected override string About =>
        "Compare trial counts, upcoming studies and latest SEC figures for up to five symbols from list_companies. Use period, units and source links. " +
        "UpcomingCount is a lower bound if upcomingAtLimit. Amounts can span different durations. No stock quotes or investment recommendations.";
    public override JsonElement InputSchema => Schema;
    public override JsonElement OutputSchema => Output;
    private static readonly JsonElement Schema = Root(Obj(Req("symbols", List(Str(maxLength: 12, minLength: 1), minItems: 1, maxItems: 5))));
    private static readonly JsonElement Output = Root(Obj(Req("companies", List(AnyObj("Symbol, pipeline counts, SEC facts with period and filing URL"), maxItems: 5)),
        Req("mixedPeriods", Bool("A metric spans different reporting intervals across companies")),
        Req("truncated", Bool())));

    private sealed record Row(string Symbol, string AppUrl, int StudyCount, int UpcomingCount, IReadOnlyList<CompanyKindCount> Kinds,
        string? Cik, DateTimeOffset? RefreshedAt, IReadOnlyList<ReportedFact> Latest)
    {
        public bool UpcomingAtLimit => UpcomingCount == GetCompanyPipeline.MaxUpcoming;
    }

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken ct)
    {
        var rows = new List<Row>();
        foreach (var symbol in input.Symbols.Select(s => s.ToUpperInvariant()).Distinct(StringComparer.Ordinal))
        {
            var facts = await Services.Mediator.Send(new GetCompanyFacts(caller.Sub, caller.WorkspaceSlug, symbol), ct);
            var pipeline = await Services.Mediator.Send(new GetCompanyPipeline(caller.Sub, caller.WorkspaceSlug, symbol), ct);
            // On the same filing and end date, prefer the longer cumulative period deterministically.
            var latest = facts.Facts.OrderByDescending(f => f.End).ThenByDescending(f => f.Filed).ThenBy(f => f.Start)
                .DistinctBy(f => (f.Metric, f.Currency)).ToList();
            rows.Add(new Row(symbol, ToolText.CompanyLink(Services.App, caller.WorkspaceSlug, symbol),
                pipeline.StudyCount, pipeline.Upcoming.Count, pipeline.Kinds, facts.Cik, facts.RefreshedAt, latest));
        }
        return FitList(rows, 5, (shown, cut) =>
        {
            var mixed = shown.SelectMany(row => row.Latest).GroupBy(f => f.Metric)
                .Any(group => group.Select(f => (f.Start, f.End)).Distinct().Skip(1).Any());
            var warning = mixed ? "Reporting periods differ. Compare like periods only." : "Compare like periods only.";
            return new ToolOutput(new { Companies = shown, MixedPeriods = mixed, Truncated = cut },
                $"Clinical studies and latest reported figures. {warning}\n" + string.Join("\n", shown.Select(row =>
                    $"{row.Symbol} · {row.StudyCount} studies, {row.UpcomingCount}{(row.UpcomingAtLimit ? "+" : "")} due within a year · {row.AppUrl}\n" +
                    string.Join("\n", row.Latest.Select(f => $"- {f.Metric} {f.Value} {f.Currency} · {Period(f)} · {f.SourceUrl}")))), cut);
        });
    }

    public static string Period(ReportedFact fact)
    {
        return fact.Start is { } start
            ? FormattableString.Invariant($"{start:yyyy-MM-dd} – {fact.End:yyyy-MM-dd}")
            : FormattableString.Invariant($"As of {fact.End:yyyy-MM-dd}");
    }
}

public sealed class ExportResearchTool(ToolServices services) : ResearchTool<ExportResearchTool.Input>(services)
{
    public sealed record Input(ExploreFilters? Filters, int? Limit);
    public override string Name => "export_research";
    public override string Title => "Export research records as CSV";
    protected override string About =>
        "Export a bounded CSV of the newest Explore results with source URLs, Biostox links and comparable facts. " +
        "When truncated, narrow the filters or open Explore to download the larger export.";
    public override JsonElement InputSchema => Schema;
    public override JsonElement OutputSchema => Output;
    private static readonly JsonElement Schema = Root(Obj(ToolFilters.Optional(), Opt("limit", Int(1, 100, "Maximum rows, default 25"))));
    private static readonly JsonElement Output = Root(Obj(Req("total", Count()), Req("rows", Count()), Req("csv", Str()),
        Req("fileName", Str()), Req("appUrl", Str()), Req("truncated", Bool())));

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken ct)
    {
        var filters = input.Filters ?? new ExploreFilters();
        var result = await Services.Mediator.Send(new ExportExplore(caller.Sub, caller.WorkspaceSlug, filters)
        {
            // Allow for JSON escaping and the Markdown copy. CSV cells have already been formula-neutralized.
            Limit = input.Limit ?? 25, MaxCsvBytes = (MaxResultBytes - 8192) / 7
        }, ct);
        var csv = Encoding.UTF8.GetString(result.Content).TrimStart('\uFEFF');
        var link = ExploreLink(caller, null, filters);
        return new ToolOutput(new { result.Total, result.Rows, Csv = csv, result.FileName, AppUrl = link, result.Truncated },
            $"{result.Rows} of {result.Total} records · {link}\n\n{csv}", result.Truncated);
    }
}

public sealed class TodayTool(ToolServices services) : ResearchTool<TodayTool.Input>(services)
{
    public sealed record Input(int? Limit);
    public override string Name => "today";
    public override string Title => "Read your Today briefing";
    protected override string About =>
        "Read a personal briefing of fresh arrivals, tracked changes, and clinical studies and FDA dates that are coming up, related to your follows. " +
        "Does not mark anything reviewed. Study dates are registry estimates. Use whats_new or upcoming_readouts for details.";
    public override JsonElement InputSchema => Schema;
    public override JsonElement OutputSchema => Output;
    private static readonly JsonElement Schema = Root(Obj(Opt("limit", Int(1, 10, "Items per section, default 5"))));
    private static readonly JsonElement Output = Root(Obj(
        Req("since", Timestamp()), Req("followCount", OrNull(Count())), Req("appUrl", Str()),
        Req("updates", List(AnyObj("Record ID, title, publisher, kind and upTo for review_item"))),
        Req("readouts", List(AnyObj("A study with its estimated completion date and phase, or an FDA decision or meeting (no phase), and its link"))), Req("truncated", Bool())));

    private sealed record Update(string Id, string Title, string Publisher, string Kind, DateTimeOffset UpTo, string AppUrl);

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken ct)
    {
        var limit = input.Limit ?? 5;
        var feed = await Services.Mediator.Send(new GetNew(caller.Sub, caller.WorkspaceSlug, Limit: limit), ct);
        var ahead = new GetReadouts(caller.Sub, caller.WorkspaceSlug, new ExploreFilters(), Following: true, Limit: limit);
        var readouts = await Services.Mediator.Send(ahead, ct);
        var fdaDates = await Services.Mediator.Send(ahead with { List = ReadoutList.FdaDates }, ct);
        string LinkTo(string id) => ToolText.DevelopmentLink(Services.App, caller.WorkspaceSlug, id);
        var updates = feed.Items.Select(x => new Update(x.Id, ToolText.Inline(x.Title, 240), ToolText.Inline(x.Publisher, 100),
                "arrival", x.FirstSeenAt, LinkTo(x.Id)))
            .Concat((feed.Changes ?? []).Take(limit).Select(x => new Update(x.Id, ToolText.Inline(x.Title, 240), ToolText.Inline(x.Publisher, 100),
                "change", x.LatestAt, LinkTo(x.Id))))
            .OrderByDescending(x => x.UpTo).ToList();
        var coming = readouts.Items.Select(r => r.Study!).Select(s => (s.Id, s.Title, Date: s.PrimaryCompletionDate ?? s.CompletionDate, Stage: (string?)s.Stage))
            .Concat(fdaDates.Items.Select(r => r.FdaDate!).Select(f => (f.Id, f.Title, Date: (string?)f.Due, Stage: (string?)null)))
            .OrderBy(x => x.Date, StringComparer.Ordinal).ToList();
        var dates = coming.Take(limit).Select(x => new { x.Id, Title = ToolText.Inline(x.Title, 240), x.Date, x.Stage, AppUrl = LinkTo(x.Id) }).ToList();
        var truncated = feed.NextCursor != null || feed.NextChangesCursor != null || feed.Changes?.Count > limit || readouts.NextCursor != null || coming.Count > limit;
        var appUrl = Link(caller, "today");
        return FitList(updates, updates.Count, (shown, cut) => new ToolOutput(new
        {
            feed.Since, readouts.FollowCount, Updates = shown, Readouts = dates, AppUrl = appUrl, Truncated = truncated || cut
        }, $"{readouts.FollowCount} follows · {appUrl}\n" +
            string.Join("\n", shown.Select(x => $"- {x.Kind} {x.UpTo:O} · {x.Title} · {x.AppUrl}")) + "\n" +
            string.Join("\n", dates.Select(x => $"- {(x.Stage is null ? "FDA" : "Estimated")} {x.Date} · {x.Title} · {x.AppUrl}")), truncated || cut));
    }
}

public sealed class ReviewItemTool(ToolServices services) : ResearchTool<ReviewItemTool.Input>(services)
{
    public sealed record Input(string Id, string Kind, DateTimeOffset UpTo);
    public override string Name => "review_item";
    public override string Title => "Mark one update reviewed";
    public override ToolScope Scope => ToolScope.Follow;
    public override IReadOnlyList<ToolClient> Clients => [ToolClient.Connection];
    protected override string About =>
        "Mark one arrival or change personally reviewed through the exact timestamp shown in today (or firstSeenAt/latestAt in whats_new). " +
        "Only do this when asked. A later change remains unread.";
    public override JsonElement InputSchema => Schema;
    public override JsonElement OutputSchema => Output;
    private static readonly JsonElement Schema = Root(Obj(Req("id", Str(maxLength: 160, minLength: 1)),
        Req("kind", OneOf(["arrival", "change"])), Req("upTo", Timestamp())));
    private static readonly JsonElement Output = Schema;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken ct)
    {
        var review = await Services.Mediator.Send(new ReviewNew(caller.Sub, caller.WorkspaceSlug, input.Id, input.Kind, input.UpTo), ct);
        return new ToolOutput(review, $"Reviewed {review.Kind} for {review.Id} through {review.UpTo:O}.");
    }
}

public sealed class SaveViewTool(ToolServices services) : ResearchTool<SaveViewTool.Input>(services)
{
    public sealed record Input(string Name, string Lens, ExploreFilters? Filters, bool ShareWithTeam);
    public override string Name => "save_view";
    public override string Title => "Save an Explore view";
    public override ToolScope Scope => ToolScope.Views;
    public override IReadOnlyList<ToolClient> Clients => [ToolClient.Connection];
    protected override string About =>
        "Create a saved Explore view in the connected workspace. In Personal use shareWithTeam=false. " +
        "In Team this shares the name and filters with every member. Require an explicit request to share and set shareWithTeam=true. Never overwrite.";
    public override JsonElement InputSchema => Schema;
    public override JsonElement OutputSchema => Output;
    private static readonly JsonElement Schema = Root(Obj(Req("name", Str(maxLength: SavedView.MaxNameLength, minLength: 1)),
        Req("lens", OneOf(LensNames)), ToolFilters.Optional(), Req("shareWithTeam", Bool())));
    private static readonly JsonElement Output = Root(Obj(Req("id", Str()), Req("name", Str()), Req("query", AnyObj()),
        Req("sharedWithTeam", Bool()), Req("appUrl", Str())));

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken ct)
    {
        if (caller.IsTeam != input.ShareWithTeam)
            throw new ToolException(ToolErrors.InvalidInput, caller.IsTeam
                ? "Team views are visible to every member. Only retry with shareWithTeam=true after an explicit request to share."
                : "Personal views cannot be shared with a team. Use shareWithTeam=false.");
        var filters = input.Filters ?? new ExploreFilters();
        var view = await Services.Mediator.Send(new CreateSavedView(caller.Sub, caller.WorkspaceSlug, input.Name, UrlLens(input.Lens), filters), ct);
        var appUrl = ExploreLink(caller, view.Query.Lens, filters);
        return new ToolOutput(new { view.Id, view.Name, view.Query, SharedWithTeam = caller.IsTeam, AppUrl = appUrl },
            $"Saved {ToolText.Inline(view.Name)} {(caller.IsTeam ? "for all team members" : "in Personal")} · {appUrl}");
    }
}
