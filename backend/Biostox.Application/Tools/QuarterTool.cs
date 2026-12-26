using System.Globalization;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary><c>quarter_review</c>: what changed for a topic in a quarter, against the quarter before.</summary>
public sealed class QuarterTool(ToolServices services) : BiostoxTool<QuarterTool.Input>(services)
{
    public sealed record Input(ExploreFilters? Filters, string? Quarter = null);

    private const int MaxText = 300;

    private static readonly JsonElement InputJson = Root(Obj(
        ToolFilters.Optional(),
        Opt("quarter", Str("A calendar quarter such as 2026q3; the running one when left out", maxLength: 6))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("quarter", Str()), Req("from", Str()), Req("through", Str()), Req("beforeFrom", Str()), Req("beforeThrough", Str()),
        Req("running", Bool("The quarter isn't over: both have as many days")),
        Req("counts", List(Obj(
            Req("id", Str()), Req("label", Str()), Req("now", Count()), Req("before", OrNull(Count("Null when Biostox can't know it")))), maxItems: 20)),
        Req("lists", List(Obj(
            Req("kind", OneOf(Enum.GetNames<QuarterListKind>())), Req("total", Count("How many there are")),
            Req("items", List(Obj(
                Req("id", Str("The development's id, for get_development")), Req("title", Str()), Req("date", Str("yyyy-MM-dd, or yyyy-MM")),
                Req("organization", OrNull(Str())), Req("phases", List(Str(), maxItems: 4)), Req("whyStopped", OrNull(Str())), Req("url", Str())),
                maxItems: QueryQuarter.Take))), maxItems: 5)),
        Req("newcomers", List(Obj(
            Req("kind", OneOf(Enum.GetNames<SubjectKind>())), Req("total", Count()),
            Req("items", List(Obj(Req("id", Str("A subject id")), Req("label", Str()), Req("studies", Count())), maxItems: QueryQuarter.Take))), maxItems: 2)),
        Req("truncated", Bool())));

    public override string Name => "quarter_review";
    public override string Title => "Review what changed in a quarter";
    protected override string About =>
        "Says what changed for a topic in a calendar quarter against the quarter before: new clinical studies by phase, studies that reached their main " +
        "completion date, posted results or stopped, FDA approvals, awards and other records, with the main ones of each and the organizations and " +
        "treatments whose first study it was. Name the topic with filters.q, a subject, a structure or a domain; since and kinds don't apply. " +
        "Sources publish some records weeks late, so a running quarter still fills up. \"First study\" means the first that Biostox has.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var filters = (input.Filters ?? new ExploreFilters()) with { Since = input.Quarter };
        var review = await Services.Mediator.Send(new QueryQuarter(caller.Sub, caller.WorkspaceSlug, filters), cancellationToken);
        // As many of each list as fit.
        return FitList(Enumerable.Range(1, QueryQuarter.Take).ToList(), QueryQuarter.Take, (shown, _) => Shape(review, caller.WorkspaceSlug, shown.Count));
    }

    private ToolOutput Shape(QuarterReview review, string slug, int take)
    {
        var clip = new TextClipper();
        var lists = review.Lists.Select(list => new
        {
            list.Kind, list.Total,
            Items = list.Items.Take(take).Select(i => new
            {
                i.Id, Title = clip.Clip(i.Title, MaxText), i.Date, Organization = clip.ClipOrNull(i.Organization, MaxText), i.Phases,
                WhyStopped = clip.ClipOrNull(i.WhyStopped, MaxText), Url = ToolText.DevelopmentLink(Services.App, slug, i.Id)
            }).ToList()
        }).ToList();
        var newcomers = review.Newcomers.Select(n => n with { Items = n.Items.Take(take).Select(i => i with { Label = clip.Clip(i.Label, MaxText) }).ToList() }).ToList();

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{review.Label}, {Day(review.From)} to {Day(review.Through)}, against {Day(review.BeforeFrom)} to {Day(review.BeforeThrough)}.\n\n");
        foreach (var count in review.Counts)
            text.Append(CultureInfo.InvariantCulture, $"- {count.Label}: {count.Now} (before: {count.Before?.ToString(CultureInfo.InvariantCulture) ?? "not known"})\n");
        foreach (var list in lists)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{list.Kind} ({list.Total}):\n");
            foreach (var i in list.Items)
            {
                var details = new[] { i.Date, i.Organization, string.Join(", ", i.Phases), i.WhyStopped }.OfType<string>().Where(d => d.Length > 0);
                text.Append(CultureInfo.InvariantCulture, $"- **{ToolText.Inline(i.Title)}** · {string.Join(" · ", details.Select(d => ToolText.Inline(d)))} · id `{i.Id}`\n");
            }
        }
        foreach (var group in newcomers)
            text.Append(CultureInfo.InvariantCulture, $"\nFirst study here, {group.Kind} ({group.Total}): {string.Join("; ", group.Items.Select(i => $"{ToolText.Inline(i.Label)} ({i.Studies})"))}\n");
        var truncated = clip.Cut || lists.Any(l => l.Items.Count < l.Total) || newcomers.Any(n => n.Items.Count < n.Total);
        return new ToolOutput(new
        {
            review.Quarter, review.From, review.Through, review.BeforeFrom, review.BeforeThrough, review.Running, review.Counts, Lists = lists,
            Newcomers = newcomers, Truncated = truncated
        }, text.ToString(), truncated);
    }

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
