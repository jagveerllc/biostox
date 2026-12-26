using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Catalogs;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary>A Catalogs entry as tools show it (text fields cut, and its Biostox link).</summary>
public sealed record ToolCatalogItem(
    string Id,
    string Name,
    string Description,
    string Website,
    string? Organization,
    string? License,
    string Origin,
    IReadOnlyList<CatalogMembershipView> Memberships,
    string Url)
{
    public static ToolCatalogItem From(CatalogItemView item, string url, TextClipper clip) => new(
        item.Id, clip.Clip(item.Name), clip.Clip(item.Description), clip.Clip(item.Website), clip.ClipOrNull(item.Organization),
        clip.ClipOrNull(item.License), item.Origin, item.Memberships, url);

    public static JsonObject Schema(params Property[] more) => Obj(
    [
        Req("id", Str("The entry's id, for get_catalog_item")),
        Req("name", Str()),
        Req("description", Str()),
        Req("website", Str()),
        Req("organization", OrNull(Str())),
        Req("license", OrNull(Str())),
        Req("origin", OneOf(CatalogOriginNames, "curated and biodev entries were reviewed; biotools come from the bio.tools registry")),
        Req("memberships", List(Obj(Req("catalogId", Str()), Req("tags", List(Str())),
            Req("tagLabels", List(Str(), description: "Each tag's display label, in the same order"))), description: "The first is its primary catalog")),
        Req("url", Str("The entry in Biostox")),
        .. more
    ]);

    public static readonly IReadOnlyList<string> CatalogOriginNames =
        [Domain.Catalogs.CatalogOrigins.Curated, Domain.Catalogs.CatalogOrigins.BioDev, Domain.Catalogs.CatalogOrigins.BioTools,
         Domain.Catalogs.CatalogOrigins.Suggestion];

    public void AppendTo(StringBuilder text)
    {
        text.Append(CultureInfo.InvariantCulture, $"- **{ToolText.Inline(Name, 200)}** · {string.Join(", ", Memberships.Select(m => m.CatalogId))}")
            .Append(Organization is { Length: > 0 } organization ? $" · {ToolText.Inline(organization, 120)}" : "")
            .Append(CultureInfo.InvariantCulture, $" · {Origin} · id `{Id}`\n")
            .Append("  ").Append(ToolText.Inline(Website, 300));
        if (Description.Length > 0)
            text.Append(" — ").Append(ToolText.Inline(Description, 280));
        text.Append('\n');
    }
}

/// <summary><c>search_catalog</c>: Catalogs' entries, reviewed ones first, then the bio.tools registry, each by name.</summary>
public sealed class SearchCatalogTool(ToolServices services) : BiostoxTool<SearchCatalogTool.Input>(services)
{
    public sealed record Input(string? Catalog, string? Q, IReadOnlyList<string>? Tags, string? Cursor, int? Limit);

    public const int MaxLimit = 25;
    public const int DefaultLimit = 10;

    private static readonly JsonElement InputJson = Root(Obj(
        Opt("catalog", OneOf(CatalogDefinitions.All.Select(c => c.Id), "Only this catalog")),
        Opt("q", Str("Words to find at the start of words in names, organizations, tags and descriptions", maxLength: QueryCatalogs.MaxQueryLength)),
        Opt("tags", List(Str(maxLength: 120), maxItems: QueryCatalogs.MaxTagFilters, description: "Tags within the chosen catalog; an entry must have all of them")),
        Opt("cursor", Str("nextCursor from the previous page", maxLength: 600)),
        Opt("limit", Int(1, MaxLimit, $"At most this many entries (default {DefaultLimit})"))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("total", Count("Entries matching")),
        Req("catalogs", OrNull(List(Obj(Req("id", Str()), Req("name", Str()), Req("description", Str()), Req("count", Count())),
            description: "The six catalogs, on the first page"))),
        Req("tags", OrNull(List(Obj(Req("tag", Str()), Req("count", Count()), Req("label", Str("Its display label"))), maxItems: 50,
            description: "The chosen catalog's most used tags among the matches, on the first page"))),
        Req("items", List(ToolCatalogItem.Schema(), maxItems: MaxLimit)),
        Req("nextCursor", OrNull(Str())),
        Req("truncated", Bool())));

    public override string Name => "search_catalog";
    public override string Title => "Search the Biostox catalog";
    protected override string About =>
        "Searches Catalogs, Biostox's directory of biotechnology tools, models, instruments, companies and datasets " +
        "(reviewed entries first, then the bio.tools registry), by words, catalog and tags. Returns at most 25 a page with nextCursor.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var page = await Services.Mediator.Send(new QueryCatalogs(caller.Sub, caller.WorkspaceSlug, input.Catalog, input.Q, input.Tags,
            input.Cursor, input.Limit ?? DefaultLimit), cancellationToken);
        var clip = new TextClipper();
        var items = page.Items.Select(i => ToolCatalogItem.From(i, ToolText.CatalogLink(Services.App, caller.WorkspaceSlug, i.Id), clip)).ToList();
        var catalogs = page.Catalogs?.Select(c => c with { Description = clip.Clip(c.Description) }).ToList();
        var tags = page.Tags?.Take(50).ToList();
        return FitList(items, items.Count, (shown, cut) =>
        {
            // Entries left out to fit can't be reached by the page's cursor; the caller narrows the search instead.
            var next = cut ? null : page.NextCursor;
            var text = new StringBuilder();
            text.Append(CultureInfo.InvariantCulture, $"{page.Total} entries match; {shown.Count} shown.\n\n");
            foreach (var item in shown)
                item.AppendTo(text);
            ToolShapes.AppendNext(text, next, cut || clip.Cut);
            return new ToolOutput(new { page.Total, Catalogs = catalogs, Tags = tags, Items = shown, NextCursor = next, Truncated = cut || clip.Cut },
                text.ToString(), cut || clip.Cut, next);
        });
    }
}

/// <summary><c>get_catalog_item</c>: one Catalogs entry with its catalogs, tags and sources.</summary>
public sealed class GetCatalogItemTool(ToolServices services) : BiostoxTool<GetCatalogItemTool.Input>(services)
{
    public sealed record Input(string Id);

    private static readonly JsonElement InputJson = Root(Obj(Req("id", Str("An entry id from search_catalog", maxLength: 120, minLength: 1))));

    private static readonly JsonElement OutputJson = Root(ToolCatalogItem.Schema(
        Req("sources", List(Obj(Req("title", Str()), Req("url", Str()), Req("accessedOn", Str())), maxItems: 50,
            description: "Where the entry's facts come from")),
        Req("enrichment", OrNull(Obj(Req("provider", Str()), Req("model", Str()), Req("promptVersion", Str()), Req("processedAt", Timestamp())))),
        Req("truncated", Bool())));

    public override string Name => "get_catalog_item";
    public override string Title => "Read a catalog entry";
    protected override string About => "Reads one Catalogs entry: its description, website, organization, licence, catalogs and tags, and its sources.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var view = await Services.Mediator.Send(new GetCatalogItem(caller.Sub, caller.WorkspaceSlug, input.Id), cancellationToken);
        var clip = new TextClipper();
        var item = ToolCatalogItem.From(view, ToolText.CatalogLink(Services.App, caller.WorkspaceSlug, view.Id), clip);
        var sources = view.Sources.Take(50).Select(s => new CatalogSourceView(clip.Clip(s.Title), clip.Clip(s.Url), s.AccessedOn)).ToList();
        var truncated = clip.Cut || view.Sources.Count > 50;
        var text = new StringBuilder();
        item.AppendTo(text);
        foreach (var membership in item.Memberships.Where(m => m.Tags.Count > 0))
            text.Append("  ").Append(membership.CatalogId).Append(" tags: ").Append(string.Join(", ", membership.Tags)).Append('\n');
        if (item.License is { Length: > 0 } license)
            text.Append("  Licence: ").Append(ToolText.Inline(license, 120)).Append('\n');
        foreach (var source in sources)
            text.Append("  Source: ").Append(ToolText.Inline(source.Title, 200)).Append(" — ").Append(ToolText.Inline(source.Url, 300)).Append('\n');
        text.Append("  Biostox: ").Append(item.Url).Append('\n');
        var enrichment = view.Enrichment is { } e ? new { e.Provider, e.Model, e.PromptVersion, e.ProcessedAt } : null;
        return new ToolOutput(new
        {
            item.Id, item.Name, item.Description, item.Website, item.Organization, item.License, item.Origin, item.Memberships, item.Url,
            Sources = sources, Enrichment = enrichment, Truncated = truncated
        }, text.ToString(), truncated);
    }
}
