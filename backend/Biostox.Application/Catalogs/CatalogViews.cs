namespace Biostox.Application.Catalogs;

/// <summary>A catalog and the number of visible entries in it (search and tags don't change it).</summary>
public sealed record CatalogSummary(string Id, string Name, string Description, int Count);

/// <summary>A tag with how many entries carry it, and its display label (<see cref="CatalogTags.Label"/>).</summary>
public sealed record CatalogTagCount(string Tag, int Count, string Label);

/// <summary>A catalog an entry is in, with its tags there and their display labels (in the same order).</summary>
public sealed record CatalogMembershipView(string CatalogId, IReadOnlyList<string> Tags, IReadOnlyList<string> TagLabels);

public sealed record CatalogSourceView(string Title, string Url, string AccessedOn);

public sealed record CatalogEnrichmentView(string Provider, string Model, string PromptVersion, DateTimeOffset ProcessedAt);

/// <summary>
/// An entry: its first membership is its primary catalog.
/// <see cref="Hidden"/> is set only for curators.
/// </summary>
public sealed record CatalogItemView(string Id, string Name, string Description, string Website, string? Organization,
    string? License, string Origin, IReadOnlyList<CatalogMembershipView> Memberships, IReadOnlyList<CatalogSourceView> Sources,
    CatalogEnrichmentView? Enrichment, bool? Hidden = null);

/// <summary>
/// A page of the <see cref="Total"/> entries that match, in name order. The catalogs, tags, entry count and last update
/// come with the first page (no cursor) only: <see cref="Catalogs"/> counts every visible entry, <see cref="Tags"/> the selected catalog's tags
/// among the entries matching the search (not narrowed by the tag filter), <see cref="Entries"/> the visible entries
/// (each counted once, however many catalogs it is in).
/// </summary>
public sealed record CatalogPage(IReadOnlyList<CatalogSummary>? Catalogs, IReadOnlyList<CatalogTagCount>? Tags, int? Entries,
    DateTimeOffset? UpdatedAt, IReadOnlyList<CatalogItemView> Items, int Total, string? NextCursor);

/// <summary>A suggestion, as its submitter and curators see it. It names neither the person nor the workspace.</summary>
public sealed record CatalogSuggestionView(Guid Id, string Name, string Url, string CatalogId, string Description,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset? ReviewedAt, string? Note, string? ItemId);

public sealed record CatalogSuggestionsPage(IReadOnlyList<CatalogSuggestionView> Items, string? NextCursor)
{
    /// <summary>Every catalog a suggestion can go into.</summary>
    public IReadOnlyList<CatalogDefinition> Catalogs => CatalogDefinitions.All;
}

/// <summary>The filters of a Catalogs page, checked: a known catalog, tags only within it, search tokens.</summary>
public sealed record CatalogCriteria(string? Catalog, string? Query, IReadOnlyList<string> Tags);
