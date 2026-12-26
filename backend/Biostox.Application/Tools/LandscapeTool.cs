using System.Globalization;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary><c>landscape</c>: who studies what, and in which phase.</summary>
public sealed class LandscapeTool(ToolServices services) : BiostoxTool<LandscapeTool.Input>(services)
{
    public sealed record Input(ExploreFilters? Filters, SubjectKind Rows = SubjectKind.Organization, int? Limit = null);

    public const int MaxLimit = 50;
    public const int DefaultLimit = 25;

    private static readonly IReadOnlyList<StudyFilter> Phases = StudyFilters.All.Where(f => f.Group == "Phase").ToList();

    private static readonly JsonElement InputJson = Root(Obj(
        ToolFilters.Optional(),
        Opt("rows", OneOf(QueryLandscape.RowKinds.Select(k => k.ToString()).ToList(), "What to count the studies by (default Organization)")),
        Opt("limit", Int(1, MaxLimit, $"At most this many rows (default {DefaultLimit})"))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("studies", Count("Clinical studies matching, each counted once")),
        Req("total", Count("Rows there are")),
        Req("rows", List(Obj([Req("id", Str("The subject's id, for the subject and with filters")), Req("label", Str()), Req("studies", Count()),
            .. Phases.Select(p => Req(Field(p), Count())), Req("noPhase", Count("Studies without a phase, such as of devices"))]), maxItems: MaxLimit)),
        Req("truncated", Bool())));

    public override string Name => "landscape";
    public override string Title => "Compare who studies what, by phase";
    protected override string About =>
        "Counts the filtered clinical studies by organization, treatment or condition and by phase, the most studied first. Set filters.subject to a " +
        "condition or drug from search_subjects to see its competitors or its pipeline, and filters.study to Company for company-sponsored studies. " +
        "A study in two phases counts in both, and an organization's count has the studies it collaborates on. For the studies in a cell, use " +
        "search_developments with the same subject, the row's id as with, and the phase in study.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var result = await Services.Mediator.Send(new QueryLandscape(caller.Sub, caller.WorkspaceSlug, input.Filters ?? new ExploreFilters(), input.Rows,
            input.Limit ?? DefaultLimit), cancellationToken);
        var clip = new TextClipper();
        var rows = result.Rows.Select(r => new Dictionary<string, object>(Phases.Select(p => KeyValuePair.Create<string, object>(Field(p), r.Phases[p.Id])))
        {
            ["id"] = r.Id, ["label"] = clip.Clip(r.Label), ["studies"] = r.Studies, ["noPhase"] = r.NoPhase
        }).ToList();
        return FitList(rows, rows.Count, (shown, cut) =>
        {
            var text = new StringBuilder();
            text.Append(CultureInfo.InvariantCulture, $"{result.Studies} studies; {shown.Count} of {result.Total} rows shown.\n\n");
            foreach (var r in shown)
                text.Append(CultureInfo.InvariantCulture, $"- **{ToolText.Inline((string)r["label"])}** · {r["studies"]} studies · {string.Join(", ", Phases.Select(p => $"{p.Label}: {r[Field(p)]}"))} · id `{r["id"]}`\n");
            var truncated = cut || clip.Cut;
            return new ToolOutput(new { result.Studies, result.Total, Rows = shown, Truncated = truncated }, text.ToString(), truncated);
        });
    }

    private static string Field(StudyFilter phase) => JsonNamingPolicy.CamelCase.ConvertName(phase.Id);
}
