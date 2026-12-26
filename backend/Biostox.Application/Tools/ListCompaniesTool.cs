using System.Globalization;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary>
/// <c>list_companies</c>: the verified public issuers linked to developments, with their cached quotes.
/// Without market data every quote is null.
/// </summary>
public sealed class ListCompaniesTool(ToolServices services) : BiostoxTool<ListCompaniesTool.Input>(services)
{
    public sealed record Input;

    public const int MaxItems = 50;

    private static readonly JsonElement InputJson = Root(Obj());

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("companies", List(Obj(
            Req("symbol", Str("The market symbol, for the company filter or to follow")), Req("exchange", Str()), Req("name", Str()),
            Req("developmentCount", Count()),
            Req("quote", OrNull(Obj(Req("price", Num()), Req("change", Num()), Req("changePercent", Num()), Req("currency", OrNull(Str())),
                Req("asOf", Timestamp()), Req("provider", Str()))))), maxItems: MaxItems)),
        Req("truncated", Bool())));

    public override string Name => "list_companies";
    public override string Title => "List companies";
    protected override string About =>
        "Lists the verified public companies (market issuers) linked to developments, most developments first, with " +
        "the latest cached quote (only in Biostox's own Ask, null elsewhere). Quotes may be delayed; asOf says when.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var markets = await Services.Mediator.Send(new ListMarkets(caller.Sub, caller.WorkspaceSlug), cancellationToken);
        var clip = new TextClipper();
        var companies = markets.OrderByDescending(c => c.DevelopmentCount).ThenBy(c => c.Symbol, StringComparer.Ordinal)
            .Select(c => c with { Name = clip.Clip(c.Name), Quote = caller.Client == ToolClient.Assistant ? c.Quote : null }).ToList();
        return FitList(companies, MaxItems, (shown, cut) =>
        {
            var text = new StringBuilder();
            text.Append(CultureInfo.InvariantCulture, $"{companies.Count} companies; {shown.Count} shown.\n\n");
            foreach (var c in shown)
            {
                text.Append(CultureInfo.InvariantCulture, $"- **{c.Symbol}** ({c.Exchange}) {ToolText.Inline(c.Name, 200)} · {c.DevelopmentCount} developments");
                if (c.Quote is { } q)
                    text.Append(CultureInfo.InvariantCulture,
                        $" · {q.Price} {q.Currency} ({q.ChangePercent:+0.##;-0.##;0}%) as of {ToolShapes.Time(q.AsOf)}, {q.Provider}");
                text.Append('\n');
            }
            return new ToolOutput(new { Companies = shown, Truncated = cut || clip.Cut }, text.ToString(), cut || clip.Cut);
        });
    }
}
