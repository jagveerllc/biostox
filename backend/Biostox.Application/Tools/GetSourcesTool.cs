using System.Globalization;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary><c>get_sources</c>: each source's freshness, as Explore's Sources drawer shows it.</summary>
public sealed class GetSourcesTool(ToolServices services) : BiostoxTool<GetSourcesTool.Input>(services)
{
    public sealed record Input;

    private static readonly JsonElement InputJson = Root(Obj());

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("sources", List(Obj(
            Req("key", Str()), Req("label", Str()), Req("publisher", Str()),
            Req("area", OneOf([ExploreSources.ExploreArea, ExploreSources.CatalogsArea],
                "explore: its records are developments; catalogs: bio.tools, whose records are Catalogs entries")),
            Req("enabled", Bool()),
            Req("lastSuccessAt", OrNull(Timestamp())), Req("lastAttemptAt", OrNull(Timestamp())),
            Req("lastError", OrNull(Str("A short message, only while the source is failing"))),
            Req("code", OrNull(Str("The failure's code, such as http-503, only while the source is failing"))),
            Req("itemCount", Count()), Req("newLast24h", Count("Records first seen in the last day, not counting a first run's backfill")),
            Req("nextRunAt", OrNull(Timestamp())),
            Req("terms", Str("The source's terms of use"))), maxItems: 50)),
        Req("truncated", Bool())));

    public override string Name => "get_sources";
    public override string Title => "Check source coverage and freshness";
    protected override string About =>
        "Lists Biostox's public sources (ClinicalTrials.gov, FDA approvals through openFDA, SEC filings, PubMed, bioRxiv, medRxiv, " +
        "NIH RePORTER, NSF, news feeds, bio.tools and the bundled collection), with whether each is on here, when it last " +
        "synced, how many records it holds, how many arrived in the last day, and its terms.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var sources = await Services.Mediator.Send(new GetExploreSources(caller.Sub, caller.WorkspaceSlug), cancellationToken);
        var clip = new TextClipper();
        var list = sources.Select(s => s with { Label = clip.Clip(s.Label), Publisher = clip.Clip(s.Publisher), Terms = clip.Clip(s.Terms),
            LastError = clip.ClipOrNull(s.LastError) }).ToList();
        return FitList(list, 50, (shown, cut) =>
        {
            var text = new StringBuilder();
            foreach (var s in shown)
            {
                text.Append(CultureInfo.InvariantCulture,
                    $"- **{ToolText.Inline(s.Label)}** (`{s.Key}`, {ToolText.Inline(s.Publisher, 120)}){(s.Enabled ? "" : " · off")} · {s.ItemCount} {(s.Area == ExploreSources.CatalogsArea ? "Catalogs entries" : "records")}, {s.NewLast24h} new in 24 h · last sync {ToolShapes.Time(s.LastSuccessAt)}");
                if (s.LastError is { } error)
                    text.Append(" · failing (").Append(s.Code ?? "error").Append("): ").Append(ToolText.Inline(error, 200));
                text.Append('\n');
            }
            // The drawer also carries trial sweep diagnostics. Keep the public tool's existing strict schema.
            var output = shown.Select(s => new
            {
                s.Key, s.Label, s.Publisher, s.Area, s.Enabled, s.LastSuccessAt, s.LastAttemptAt, s.LastError, s.Code,
                s.ItemCount, s.NewLast24h, s.NextRunAt, s.Terms
            }).ToList();
            return new ToolOutput(new { Sources = output, Truncated = cut || clip.Cut }, text.ToString(), cut || clip.Cut);
        });
    }
}
