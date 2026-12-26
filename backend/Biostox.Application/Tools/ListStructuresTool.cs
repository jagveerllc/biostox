using System.Globalization;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary><c>list_structures</c>: the lenses, structures, domains and record kinds with how many filtered developments each has.</summary>
public sealed class ListStructuresTool(ToolServices services) : BiostoxTool<ListStructuresTool.Input>(services)
{
    public sealed record Input(ExploreFilters? Filters);

    public const int MaxItems = 50;

    private static readonly JsonElement InputJson = Root(Obj(ToolFilters.Optional()));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("revision", Count("The classification revision")),
        Req("total", Count("Developments matching the filters")),
        Req("lenses", List(Obj(Req("id", Str()), Req("label", Str()), Req("count", Count())), maxItems: MaxItems)),
        Req("structures", List(Obj(Req("id", Str()), Req("lens", Str()), Req("label", Str()), Req("parentId", OrNull(Str())),
            Req("count", Count())), maxItems: MaxItems)),
        Req("domains", List(Obj(Req("id", Str()), Req("label", Str()), Req("count", Count(
            "Developments in the domain, with every filter but domains"))), maxItems: MaxItems)),
        Req("kinds", List(Obj(Req("id", Str()), Req("label", Str()), Req("count", Count(
            "Developments of the kind, with every filter but kinds"))), maxItems: MaxItems)),
        Req("truncated", Bool())));

    public override string Name => "list_structures";
    public override string Title => "Explore biological structures and domains";
    protected override string About =>
        "Lists Explore's lenses (Body, Cell, Ecosystem, Production, Industry, Consumer, Laboratory, Markets, Globe, Network), " +
        "their structures (Heart, Mitochondria, Soil…), the eight domains and the record kinds (clinical studies, research " +
        "awards, FDA approvals, preprints, SEC filings, news, announcements), with how many developments match the filters " +
        "in each (all time unless filters.since narrows it). Use the ids as search_developments filters or to follow.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var taxonomy = await Services.Mediator.Send(new GetExploreTaxonomy(caller.Sub, caller.WorkspaceSlug), cancellationToken);
        var result = await Services.Mediator.Send(
            new QueryExplore(caller.Sub, caller.WorkspaceSlug, input.Filters ?? new ExploreFilters(), null, 1), cancellationToken);
        var facets = result.Facets!;
        var lenses = taxonomy.Lenses.Select(l => new { l.Id, l.Label, Count = facets.Lenses.GetValueOrDefault(l.Id) }).ToList();
        var structures = taxonomy.Structures.Select(s => new { s.Id, s.Lens, s.Label, s.ParentId, Count = facets.Structures.GetValueOrDefault(s.Id) })
            .ToList();
        var domains = taxonomy.Domains.Select(d => new { d.Id, d.Label, Count = facets.Domains.GetValueOrDefault(d.Id) }).ToList();
        var kinds = taxonomy.Kinds.Select(k => new { k.Id, k.Label, Count = facets.Kinds.GetValueOrDefault(k.Id) }).ToList();
        var truncated = lenses.Count > MaxItems || structures.Count > MaxItems || domains.Count > MaxItems;
        var shown = (Lenses: lenses.Take(MaxItems).ToList(), Structures: structures.Take(MaxItems).ToList(), Domains: domains.Take(MaxItems).ToList());

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{result.Total} developments match (classification revision {taxonomy.Revision}).\n\nLenses: ")
            .Append(string.Join("; ", shown.Lenses.Select(l => $"{l.Label} `{l.Id}` {l.Count}")))
            .Append("\n\nStructures:\n");
        foreach (var group in shown.Structures.GroupBy(s => s.Lens))
            text.Append("- ").Append(group.Key).Append(": ").Append(string.Join("; ", group.Select(s => $"{s.Label} `{s.Id}` {s.Count}"))).Append('\n');
        text.Append("\nDomains: ").Append(string.Join("; ", shown.Domains.Select(d => $"{d.Label} `{d.Id}` {d.Count}"))).Append('\n');
        text.Append("\nRecord kinds: ").Append(string.Join("; ", kinds.Select(k => $"{k.Label} `{k.Id}` {k.Count}"))).Append('\n');
        return new ToolOutput(new
        {
            taxonomy.Revision, result.Total, shown.Lenses, shown.Structures, shown.Domains, Kinds = kinds, Truncated = truncated
        }, text.ToString(), truncated);
    }
}
