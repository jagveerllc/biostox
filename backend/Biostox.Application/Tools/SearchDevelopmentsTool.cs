using System.Globalization;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary><c>search_developments</c>: a page of Explore's result set, newest first.</summary>
public sealed class SearchDevelopmentsTool(ToolServices services) : BiostoxTool<SearchDevelopmentsTool.Input>(services)
{
    public sealed record Input(string? Sort = null, string? Cursor = null, int Limit = DefaultLimit) : ExploreFilters;

    public const int MaxLimit = 25;
    public const int DefaultLimit = 10;

    private static readonly JsonElement InputJson = Root(Obj(
    [
        .. ToolFilters.Properties(),
        Opt("sort", OneOf(QueryExplore.Sorts, "best (best match of q first; the default with q) or newest (the default without)")),
        Opt("cursor", Str("nextCursor from the previous page", maxLength: 400)),
        Opt("limit", Int(1, MaxLimit, $"At most this many developments (default {DefaultLimit})"))
    ]));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("total", Count("Developments matching the filters")),
        Req("items", List(ToolShapes.Card(), maxItems: MaxLimit)),
        Req("nextCursor", OrNull(Str())),
        Req("truncated", Bool("A text field was cut, or items were left out to fit"))));

    public override string Name => "search_developments";
    public override string Title => "Search biotech developments";
    protected override string About =>
        "Searches Biostox's developments (clinical studies, research awards, FDA approvals, preprints, news and announcements " +
        "from public sources), newest first by event date, filtered by structure, words, domains, record kinds, company, " +
        "subject, place and time window " +
        "(all time unless since narrows it to 30d, 90d or 1y). Returns at most 25 a page with nextCursor.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var result = await Services.Mediator.Send(
            new QueryExplore(caller.Sub, caller.WorkspaceSlug, input, input.Cursor, input.Limit, Sort: input.Sort),
            cancellationToken);
        var clip = new TextClipper();
        var cards = result.Items.Select(c => ToolCard.From(c, ToolText.DevelopmentLink(Services.App, caller.WorkspaceSlug, c.Id), clip)).ToList();
        // Cards left out to fit come next: the cursor continues after the last one shown.
        return FitList(cards, cards.Count, (items, cut) =>
            Shape(result.Total, items, cut ? After(items, result.Total, input.Cursor) : result.NextCursor, cut || clip.Cut));
    }

    private static string? After(IReadOnlyList<ToolCard> items, int total, string? cursor) =>
        items.Count == 0 ? null : new ExploreCursor(items[^1].Date, items[^1].Id, total,
            (cursor is null ? 0 : ExploreCursor.Parse(cursor).Offset) + items.Count).Encode();

    private static ToolOutput Shape(int total, IReadOnlyList<ToolCard> items, string? next, bool truncated)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{total} developments match; {items.Count} shown.\n\n");
        for (var i = 0; i < items.Count; i++)
            ToolShapes.AppendCard(text, i + 1, items[i]);
        ToolShapes.AppendNext(text, next, truncated);
        return new ToolOutput(new { total, items, nextCursor = next, truncated }, text.ToString(), truncated, next);
    }
}
