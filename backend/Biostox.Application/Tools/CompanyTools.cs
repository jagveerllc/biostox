using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Markets;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary>
/// <c>get_company</c>: one company's page as data. Its identity and cached quote (null without market data), how
/// many of its records are of each kind, its clinical studies by stage, the active ones due to read out and the FDA's dates within a year
/// and the latest changes Biostox saw to its records.
/// </summary>
public sealed class GetCompanyTool(ToolServices services) : BiostoxTool<GetCompanyTool.Input>(services)
{
    public sealed record Input(string Company);

    public const int MaxStudies = 40;
    public const int MaxUpcoming = 10;
    public const int MaxChanges = 10;

    private static readonly JsonElement InputJson =
        Root(Obj(Req("company", Str("A market symbol from list_companies or a development's companies, such as MRNA", maxLength: 12, minLength: 1))));

    private static JsonObject Study() => Obj(
        Req("id", Str("A development id, for get_development")),
        Req("title", Str()),
        Req("eventDate", Str(ToolShapes.DateDescription)),
        Req("stage", Str("The furthest phase as the registry codes it: PHASE4, PHASE3, PHASE2, PHASE1, EARLY_PHASE1, or NA for none")),
        Req("phases", List(Str())),
        Req("status", OrNull(Str("The registry's overall status, such as RECRUITING or COMPLETED"))),
        Req("statusGroup", OneOf(["active", "completed", "stopped", "other"])),
        Req("interventions", List(Str())),
        Req("conditions", List(Str())),
        Req("enrollment", OrNull(Count())),
        Req("primaryCompletionDate", OrNull(Str("2027-03 or 2027-03-31, as the registry gives it"))),
        Req("primaryCompletionDateType", OrNull(Str("ESTIMATED or ACTUAL"))),
        Req("completionDate", OrNull(Str())),
        Req("hasResults", OrNull(Bool())),
        Req("whyStopped", OrNull(Str("Why a study stopped, in the sponsor's words"))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("company", Obj(
            Req("symbol", Str()), Req("exchange", Str()), Req("name", Str()),
            Req("identitySourceUrl", Str("Where the listing's identity was checked")),
            Req("appUrl", Str("The company's page in Biostox")),
            Req("quote", OrNull(Obj(Req("price", Num()), Req("change", Num()), Req("changePercent", Num()), Req("currency", OrNull(Str())),
                Req("asOf", Timestamp()), Req("provider", Str())))))),
        Req("kinds", List(Obj(Req("kind", Str()), Req("count", Count())), description: "How many of its records are of each kind")),
        Req("studyCount", Count("All of its clinical studies, listed or not")),
        Req("studies", List(Study(), maxItems: MaxStudies, description: "Its clinical studies, furthest stage first, then active before completed or stopped")),
        Req("upcoming", List(Study(), maxItems: MaxUpcoming,
            description: "Active studies whose primary completion (else completion) date is within a year, soonest first")),
        Req("fdaDates", List(Obj(
                Req("id", Str("A development id, for get_development")), Req("title", Str()),
                Req("due", Str("The day, as YYYY-MM-DD")), Req("dueIs", OneOf(ToolShapes.FdaEvents)),
                Req("dateChanged", Bool("The FDA moved the meeting to a day that only its notice has")),
                Req("drug", OrNull(Str())), Req("committee", OrNull(Str())), Req("topic", OrNull(Str()))), maxItems: MaxUpcoming,
            description: "The FDA's dates within a year, soonest first: decisions it owes by a target date (PDUFA), as the company states them, and advisory committee meetings")),
        Req("changes", List(Obj(
                Req("developmentId", Str()), Req("title", Str()), Req("field", Str()), Req("before", OrNull(Str())), Req("after", OrNull(Str())),
                Req("detectedAt", Timestamp())), maxItems: MaxChanges,
            description: "Changes Biostox saw to its records' tracked facts, newest first")),
        Req("truncated", Bool("A list or a text field was cut to fit"))));

    public override string Name => "get_company";
    public override string Title => "Inspect a company pipeline";
    protected override string About =>
        "Reads one public company (market issuer): its listing and latest cached quote (only in Biostox's own " +
        "Ask, null elsewhere; may be delayed), how many of its records are of each kind, its clinical studies by stage with status, " +
        "enrollment and completion dates, the active studies due to complete and the FDA's decisions and meetings within a year, and recent changes to its " +
        "records (a study's status, enrollment, dates or results). Dates and statuses are what the registry last said.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var market = await Services.Mediator.Send(new GetMarket(caller.Sub, caller.WorkspaceSlug, input.Company, "1M"), cancellationToken);
        if (caller.Client != ToolClient.Assistant)
            market = market with { Quote = null }; // Market data stays in Biostox.
        var pipeline = await Services.Mediator.Send(new GetCompanyPipeline(caller.Sub, caller.WorkspaceSlug, input.Company), cancellationToken);
        var clip = new TextClipper();
        var issuer = market.Issuer;
        var company = new
        {
            issuer.Symbol, issuer.Exchange, Name = clip.Clip(issuer.Name), IdentitySourceUrl = clip.Clip(issuer.IdentitySourceUrl),
            AppUrl = ToolText.CompanyLink(Services.App, caller.WorkspaceSlug, issuer.Symbol), market.Quote
        };
        var studies = pipeline.Studies.Select(s => Clip(s, clip)).ToList();
        var upcoming = pipeline.Upcoming.Take(MaxUpcoming).Select(s => Clip(s, clip)).ToList();
        var fdaDates = pipeline.FdaDates.Take(MaxUpcoming).Select(d => new FdaDate(d.Id, clip.Clip(d.Title), d.Due, ToolShapes.FdaEvent(d), d.DateChanged,
            clip.ClipOrNull(d.Drug), clip.ClipOrNull(d.Committee), clip.ClipOrNull(d.Topic))).ToList();
        var changes = pipeline.Changes.Take(MaxChanges)
            .Select(c => c with { Title = clip.Clip(c.Title), Before = clip.ClipOrNull(c.Before), After = clip.ClipOrNull(c.After) }).ToList();
        var listsCut = pipeline.Upcoming.Count > MaxUpcoming || pipeline.FdaDates.Count > MaxUpcoming || pipeline.Changes.Count > MaxChanges || studies.Count < pipeline.StudyCount;

        return FitList(studies, MaxStudies, (shown, cut) =>
        {
            var truncated = cut || listsCut || clip.Cut;
            var structured = new
            {
                Company = company, pipeline.Kinds, pipeline.StudyCount, Studies = shown, Upcoming = upcoming, FdaDates = fdaDates, Changes = changes,
                Truncated = truncated
            };
            return new ToolOutput(structured, Text(company.Symbol, company.Exchange, company.Name, company.AppUrl, market.Quote,
                pipeline, shown, upcoming, fdaDates, changes), truncated);
        });
    }

    private sealed record FdaDate(string Id, string Title, string Due, string DueIs, bool DateChanged, string? Drug, string? Committee, string? Topic);

    private static PipelineStudyView Clip(PipelineStudyView study, TextClipper clip) => study with
    {
        Title = clip.Clip(study.Title),
        Interventions = clip.ClipAll(study.Interventions, 200),
        Conditions = clip.ClipAll(study.Conditions, 200),
        WhyStopped = clip.ClipOrNull(study.WhyStopped),
        // Not in the tool's schema, and nearly always the company itself.
        Sponsor = null
    };

    private static string Text(string symbol, string exchange, string name, string appUrl, MarketQuoteView? quote, CompanyPipelineView pipeline,
        IReadOnlyList<PipelineStudyView> studies, IReadOnlyList<PipelineStudyView> upcoming,
        IReadOnlyList<FdaDate> fdaDates, IReadOnlyList<CompanyChangeView> changes)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"**{symbol}** ({exchange}) {ToolText.Inline(name, 200)} · {appUrl}\n");
        if (quote is { } q)
            text.Append(CultureInfo.InvariantCulture,
                $"Quote: {q.Price} {q.Currency} ({q.ChangePercent:+0.##;-0.##;0}%) as of {ToolShapes.Time(q.AsOf)}, {q.Provider}\n");
        text.Append("Records: ").Append(pipeline.Kinds.Count == 0
            ? "none"
            : string.Join(", ", pipeline.Kinds.Select(k => $"{k.Count} {k.Kind}"))).Append('\n');

        if (upcoming.Count > 0)
        {
            text.Append("\nDue to complete within a year (active studies, soonest first):\n");
            foreach (var s in upcoming)
                text.Append("- ").Append(Milestone(s)).Append(" · ").Append(StudyLine(s)).Append('\n');
        }
        if (fdaDates.Count > 0)
        {
            text.Append("\nThe FDA's dates within a year (soonest first):\n");
            foreach (var d in fdaDates)
            {
                var details = new[] { d.Drug, d.Committee, d.Topic }.OfType<string>().Select(x => ToolText.Inline(x, 200));
                text.Append("- ").AppendJoin(" · ", [$"{d.Due} {d.DueIs}{(d.DateChanged ? " (moved)" : "")}", ToolText.Inline(d.Title, 160), .. details, $"id `{d.Id}`"])
                    .Append('\n');
            }
        }
        text.Append(CultureInfo.InvariantCulture, $"\nClinical studies ({studies.Count} of {pipeline.StudyCount} shown, furthest stage first):\n");
        foreach (var s in studies)
            text.Append("- ").Append(StudyLine(s)).Append('\n');
        if (changes.Count > 0)
        {
            text.Append("\nChanges seen (newest first):\n");
            foreach (var c in changes)
                text.Append(CultureInfo.InvariantCulture,
                    $"- {ToolShapes.Time(c.DetectedAt)} · {ToolText.Inline(c.Title, 120)} (id `{c.DevelopmentId}`) · {c.Field}: " +
                    $"{ToolText.Inline(c.Before ?? "(none)", 120)} → {ToolText.Inline(c.After ?? "(none)", 120)}\n");
        }
        return text.ToString();
    }

    private static string Milestone(PipelineStudyView s) => s.PrimaryCompletionDate is { } primary
        ? $"primary completion {primary}{(s.PrimaryCompletionDateType is { } type ? $" ({type.ToLowerInvariant()})" : "")}"
        : $"completion {s.CompletionDate}";

    private static string StudyLine(PipelineStudyView s)
    {
        var parts = new List<string> { s.Stage, s.Status ?? "status unknown", ToolText.Inline(s.Title, 160) };
        if (s.Interventions.Count > 0)
            parts.Add("interventions: " + ToolText.Inline(string.Join("; ", s.Interventions), 200));
        if (s.Conditions.Count > 0)
            parts.Add("conditions: " + ToolText.Inline(string.Join("; ", s.Conditions), 200));
        if (s.Enrollment is { } enrollment)
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"enrollment {enrollment}"));
        if (s.HasResults == true)
            parts.Add("results posted");
        parts.Add($"id `{s.Id}`");
        return string.Join(" · ", parts);
    }
}
