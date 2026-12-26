using System.Globalization;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary>
/// <c>list_places</c>: where the filtered developments are, the 50 fullest 0.1° cells; or, given a cell,
/// the places inside it, whose keys are the <c>place</c> filter's values.
/// </summary>
public sealed class ListPlacesTool(ToolServices services) : BiostoxTool<ListPlacesTool.Input>(services)
{
    public sealed record Input(ExploreFilters? Filters, string? Cell);

    public const int MaxItems = 50;

    private static readonly JsonElement InputJson = Root(Obj(
        ToolFilters.Optional(),
        Opt("cell", Str("A cell key from a previous answer: list the places inside it instead", maxLength: 20))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("located", OrNull(Count("Developments with a place (without cell)"))),
        Req("cells", List(Obj(Req("key", Str("The cell key (latitude,longitude to 1 decimal place)")), Req("label", Str()),
            Req("latitude", Num()), Req("longitude", Num()), Req("count", Count())), maxItems: MaxItems)),
        Req("places", List(Obj(Req("key", Str("The place key, for the place filter")), Req("label", Str()), Req("count", Count())),
            maxItems: MaxItems)),
        Req("truncated", Bool())));

    public override string Name => "list_places";
    public override string Title => "Find research locations";
    protected override string About =>
        "Lists where the filtered developments are (trial sites, awardee cities, datelines) as the 50 fullest map cells, " +
        "or with cell, the places inside one cell; a place's key is the place filter of search_developments. " +
        "The time window is all time unless filters.since narrows it.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var filters = input.Filters ?? new ExploreFilters();
        var clip = new TextClipper();
        var text = new StringBuilder();
        if (input.Cell is { } cell)
        {
            var inside = await Services.Mediator.Send(new GetPlaceCell(caller.Sub, caller.WorkspaceSlug, cell, filters), cancellationToken);
            var places = inside.OrderByDescending(p => p.Count).Take(MaxItems).Select(p => new { p.Key, Label = clip.Clip(p.Label), p.Count }).ToList();
            var cut = inside.Count > MaxItems || clip.Cut;
            text.Append(CultureInfo.InvariantCulture, $"{inside.Count} places in cell {cell}; {places.Count} shown.\n\n");
            foreach (var p in places)
                text.Append(CultureInfo.InvariantCulture, $"- {ToolText.Inline(p.Label)} · {p.Count} developments · key `{p.Key}`\n");
            return new ToolOutput(new { Located = (int?)null, Cells = Array.Empty<object>(), Places = places, Truncated = cut }, text.ToString(), cut);
        }

        var result = await Services.Mediator.Send(new QueryPlaces(caller.Sub, caller.WorkspaceSlug, filters), cancellationToken);
        var cells = result.Cells.OrderByDescending(c => c.Count).Take(MaxItems)
            .Select(c => new { c.Key, Label = clip.Clip(c.Label), c.Latitude, c.Longitude, c.Count }).ToList();
        var truncated = result.Cells.Count > MaxItems || clip.Cut;
        text.Append(CultureInfo.InvariantCulture, $"{result.Located} developments have a place, in {result.Cells.Count} cells; the {cells.Count} fullest:\n\n");
        foreach (var c in cells)
            text.Append(CultureInfo.InvariantCulture, $"- {ToolText.Inline(c.Label)} · {c.Count} developments · cell `{c.Key}`\n");
        return new ToolOutput(new { Located = (int?)result.Located, Cells = cells, Places = Array.Empty<object>(), Truncated = truncated },
            text.ToString(), truncated);
    }
}
