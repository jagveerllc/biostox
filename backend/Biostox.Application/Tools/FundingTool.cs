using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary><c>research_funding</c>: which organizations are funded for a topic, where, and with how much.</summary>
public sealed class FundingTool(ToolServices services) : BiostoxTool<FundingTool.Input>(services)
{
    public sealed record Input(ExploreFilters? Filters, FundingSort Rank = FundingSort.Awards, int? Limit = null);

    public const int MaxLimit = 50;
    public const int DefaultLimit = 25;

    private static JsonObject Amount(string? description = null) => Obj(description,
        Req("awards", Count()),
        Req("reported", Count("How many of them have an amount")),
        Req("usd", OrNull(Num("The sum of those amounts in US dollars; null when none has one"))));

    private static readonly JsonElement InputJson = Root(Obj(
        ToolFilters.Optional(),
        Opt("rank", OneOf(Enum.GetNames<FundingSort>(), "What puts an organization first: how many awards it has (default), or its dollars from NIH or from NSF")),
        Opt("limit", Int(1, MaxLimit, $"At most this many organizations (default {DefaultLimit})"))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("awards", Count("Research awards matching, each counted once")),
        Req("total", Count("Organizations there are")),
        Req("nih", Amount("NIH: what it awarded for one budget year")),
        Req("nsf", Amount("NSF: what it estimates for the whole award")),
        Req("from", OrNull(Str("The date of the first award"))),
        Req("through", OrNull(Str("The date of the last award"))),
        Req("rows", List(Obj(
            Req("id", Str("The organization's id, for the subject and with filters")), Req("label", Str()), Req("place", OrNull(Str("Where most of its awards are"))),
            Req("awards", Count()), Req("nih", Amount()), Req("nsf", Amount()), Req("latest", Str("The date of its newest award"))), maxItems: MaxLimit)),
        Req("truncated", Bool())));

    public override string Name => "research_funding";
    public override string Title => "Compare who is funded for a topic";
    protected override string About =>
        "Counts the filtered research awards of NIH and NSF by the organization that got them, with its city and the dollars. Name the topic with " +
        "filters.q, a structure or a domain. NIH's dollars are for one budget year and NSF's are an estimate for the whole award, so never add the two " +
        "up or compare them, and an award without an amount is unknown, not zero. For an organization's awards, use search_developments with the " +
        "same filters, its id as subject and kinds ResearchAward.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var result = await Services.Mediator.Send(new QueryFunding(caller.Sub, caller.WorkspaceSlug, input.Filters ?? new ExploreFilters(), input.Rank,
            input.Limit ?? DefaultLimit), cancellationToken);
        var clip = new TextClipper();
        var rows = result.Rows.Select(r => r with { Label = clip.Clip(r.Label), Place = r.Place is null ? null : clip.Clip(r.Place) }).ToList();
        return FitList(rows, rows.Count, (shown, cut) =>
        {
            var text = new StringBuilder();
            text.Append(CultureInfo.InvariantCulture, $"{result.Awards} awards ({Said(result.Nih, result.Nsf)}); {shown.Count} of {result.Total} organizations shown.\n\n");
            foreach (var r in shown)
            {
                var place = r.Place is null ? "" : $" · {ToolText.Inline(r.Place)}";
                text.Append(CultureInfo.InvariantCulture, $"- **{ToolText.Inline(r.Label)}**{place} · {r.Awards} awards · {Said(r.Nih, r.Nsf)} · newest {r.Latest:yyyy-MM-dd} · id `{r.Id}`\n");
            }
            var truncated = cut || clip.Cut;
            return new ToolOutput(new { result.Awards, result.Total, result.Nih, result.Nsf, result.From, result.Through, Rows = shown, Truncated = truncated },
                text.ToString(), truncated);
        });
    }

    private static string Said(FundingAmount nih, FundingAmount nsf) =>
        string.Join("; ", new[] { Said("NIH", "for one year", nih), Said("NSF", "estimated in all", nsf) }.Where(s => s.Length > 0));

    private static string Said(string agency, string meaning, FundingAmount amount) => amount switch
    {
        { Awards: 0 } => "",
        { Usd: { } usd } => string.Create(CultureInfo.InvariantCulture, $"{agency} {amount.Awards}, ${usd:#,0} {meaning}{(amount.Reported < amount.Awards ? $" for {amount.Reported} of them" : "")}"),
        _ => $"{agency} {amount.Awards}, amounts not given"
    };
}
