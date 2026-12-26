using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Biostox.Domain.Catalogs;

/// <summary>Where a catalog entry came from: the reviewed directory, the Bio.Dev import, bio.tools or a suggestion.</summary>
public static class CatalogOrigins
{
    public const string Curated = "curated";
    public const string BioDev = "biodev";
    public const string BioTools = "biotools";
    public const string Suggestion = "suggestion";

    public static bool IsSeed(string origin) => origin is Curated or BioDev;

    /// <summary>
    /// Where entries of an origin are listed: reviewed entries (the bundled ones and approved suggestions) first, then
    /// those imported from a registry.
    /// </summary>
    public static int TierOf(string origin) => origin == BioTools ? 1 : 0;
}

/// <summary>
/// One tool, model, instrument, company or dataset in Catalogs (table <c>CatalogItems</c>), common to every
/// workspace. It belongs to one or more catalogs, each membership with its own tags. One entry per tool: see
/// <see cref="CatalogIdentity"/>. <see cref="TagText"/> repeats the tags on the row for the generated search column.
/// Text is stored as received, never as HTML.
/// </summary>
public sealed class CatalogEntry
{
    public const int MaxIdLength = 120;
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 2000;
    public const int MaxUrlLength = 2000;
    public const int MaxOrganizationLength = 200;
    public const int MaxLicenseLength = 1200;
    public const int MaxTagTextLength = 4000;
    public const int MaxMemberships = 6;
    public const int MaxTags = 12;

    private readonly List<CatalogEntryMembership> _memberships = [];

    private CatalogEntry()
    {
    }

    public string Id { get; private set; } = "";
    public string Name { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string Website { get; private set; } = "";
    public string? Organization { get; private set; }
    public string? License { get; private set; }

    /// <summary>The evidence links, as JSON: <c>[{ "title", "url", "accessedOn" }]</c>.</summary>
    public string Sources { get; private set; } = "[]";

    /// <summary>An optional AI summary's provenance, as JSON; null when the entry has none.</summary>
    public string? Enrichment { get; private set; }

    public string Origin { get; private set; } = "";

    /// <summary>Identifiers in other registries, as a JSON object (<c>{ "biotoolsId": "…" }</c>).</summary>
    public string ExternalIds { get; private set; } = "{}";

    public bool Hidden { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public string NormalizedWebsite { get; private set; } = "";
    public string NormalizedName { get; private set; } = "";
    public string SortName { get; private set; } = "";
    public string TagText { get; private set; } = "";

    /// <summary>The listing order's first key (<see cref="CatalogOrigins.TierOf"/>).</summary>
    public int Tier { get; private set; }

    /// <summary>The bio.tools registry id this entry stands for, if any (in <see cref="ExternalIds"/>).</summary>
    public string? BioToolsId => ExternalId(BioToolsKey);

    public const string BioToolsKey = "biotoolsId";

    public IReadOnlyList<CatalogEntryMembership> Memberships => _memberships;

    public static CatalogEntry Create(string id, string name, string description, string website, string? organization,
        string? license, string sources, string origin, DateTimeOffset at,
        IEnumerable<(string CatalogId, IReadOnlyList<string> Tags)> memberships)
    {
        var entry = new CatalogEntry
        {
            Id = id,
            Name = name,
            Description = description,
            Website = website,
            Organization = organization,
            License = license,
            Sources = sources,
            Origin = origin,
            Tier = CatalogOrigins.TierOf(origin),
            CreatedAt = at,
            UpdatedAt = at
        };
        entry.Describe(name, description, website, organization, license, sources);
        entry.ReplaceMemberships(memberships);
        return entry;
    }

    /// <summary>
    /// Replaces what a source says about the entry, when anything differs; returns whether it did. Hidden, the
    /// origin and the external ids stay as they are.
    /// </summary>
    public bool Update(string name, string description, string website, string? organization, string? license, string sources,
        IReadOnlyList<(string CatalogId, IReadOnlyList<string> Tags)> memberships, DateTimeOffset at)
    {
        var same = Name == name && Description == description && Website == website && Organization == organization
            && License == license && JsonNode.DeepEquals(JsonNode.Parse(Sources), JsonNode.Parse(sources)) && memberships.Count == _memberships.Count
            && _memberships.OrderBy(m => m.Ordinal).Zip(memberships).All(pair => pair.First.CatalogId == pair.Second.CatalogId
                && pair.First.Tags.SequenceEqual(pair.Second.Tags.Distinct(StringComparer.Ordinal)));
        if (same)
            return false;
        Describe(name, description, website, organization, license, sources);
        ReplaceMemberships(memberships);
        UpdatedAt = at;
        return true;
    }

    /// <summary>
    /// Sets the memberships in order (the first is the entry's primary catalog) and the search tag text. A catalog the
    /// entry stays in keeps its membership row, retagged.
    /// </summary>
    public void ReplaceMemberships(IEnumerable<(string CatalogId, IReadOnlyList<string> Tags)> memberships)
    {
        var wanted = memberships.ToList();
        _memberships.RemoveAll(m => wanted.All(w => w.CatalogId != m.CatalogId));
        for (var ordinal = 0; ordinal < wanted.Count; ordinal++)
        {
            var (catalogId, tags) = wanted[ordinal];
            var distinct = tags.Distinct(StringComparer.Ordinal).ToArray();
            if (_memberships.FirstOrDefault(m => m.CatalogId == catalogId) is { } existing)
                existing.Retag(ordinal, distinct);
            else
                _memberships.Add(new CatalogEntryMembership(Id, catalogId, ordinal, distinct));
        }
        var text = string.Join(' ', _memberships.OrderBy(m => m.Ordinal).SelectMany(m => m.Tags).Distinct(StringComparer.Ordinal)
            .Select(t => t.Replace('-', ' ')));
        TagText = StoredText.Cut(text, MaxTagTextLength);
    }

    /// <summary>Records the entry's id in another registry (<see cref="BioToolsKey"/>, ...).</summary>
    public void LinkExternal(string key, string value)
    {
        var ids = JsonNode.Parse(ExternalIds) as JsonObject ?? [];
        ids[key] = value;
        ExternalIds = ids.ToJsonString();
    }

    public string? ExternalId(string key) =>
        JsonNode.Parse(ExternalIds) is JsonObject ids && ids[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public void Hide() => Hidden = true;

    public void Unhide() => Hidden = false;

    private void Describe(string name, string description, string website, string? organization, string? license, string sources)
    {
        Name = name;
        Description = description;
        Website = website;
        Organization = organization;
        License = license;
        Sources = sources;
        NormalizedWebsite = CatalogIdentity.Website(website);
        NormalizedName = CatalogIdentity.Name(name);
        SortName = CatalogIdentity.SortKey(name);
    }
}

/// <summary>An entry's place in one catalog, with the tags that describe its role there.</summary>
public sealed class CatalogEntryMembership
{
    public const int MaxCatalogIdLength = 60;
    public const int MaxTagLength = 120;

    private CatalogEntryMembership()
    {
    }

    public CatalogEntryMembership(string itemId, string catalogId, int ordinal, string[] tags)
    {
        ItemId = itemId;
        CatalogId = catalogId;
        Ordinal = ordinal;
        Tags = tags;
    }

    public string ItemId { get; private set; } = "";
    public string CatalogId { get; private set; } = "";
    public int Ordinal { get; private set; }
    public string[] Tags { get; private set; } = [];

    public void Retag(int ordinal, string[] tags)
    {
        Ordinal = ordinal;
        if (!Tags.SequenceEqual(tags))
            Tags = tags;
    }
}

/// <summary>
/// One identity per tool: an incoming entry is the same tool as a stored one when their normalized websites are
/// equal (scheme, <c>www.</c>, default port, trailing slash and case ignored), else when their normalized names are
/// and they share a catalog (so a tool named like an instrument or a company stays a separate entry). Several stored
/// entries can share a website (two products on one vendor page), so a website matching more than one entry decides
/// only together with the name.
/// </summary>
public static class CatalogIdentity
{
    public static string Website(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return url.Trim().ToLowerInvariant();
        var host = uri.IdnHost.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
            host = host[4..];
        var port = uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
        return (host + port + uri.AbsolutePath.TrimEnd('/') + uri.Query).ToLowerInvariant();
    }

    public static string Name(string name)
    {
        var folded = name.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        var text = new StringBuilder(folded.Length);
        foreach (var c in folded)
            text.Append(char.IsLetterOrDigit(c) ? c : ' ');
        return string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The order Catalogs lists entries in: the name, case-folded, compared byte-wise.</summary>
    public static string SortKey(string name)
    {
        var key = name.Normalize(NormalizationForm.FormKC).ToLowerInvariant().Trim();
        return StoredText.Cut(key, CatalogEntry.MaxNameLength);
    }

    /// <summary>The stored entry that is the same tool, if any (<see cref="CatalogIdentity"/>).</summary>
    public static T? Match<T>(IReadOnlyCollection<T> stored, string website, string name, IReadOnlyCollection<string> catalogs,
        Func<T, string> storedWebsite, Func<T, string> storedName, Func<T, IEnumerable<string>> storedCatalogs) where T : class
    {
        var normalizedWebsite = Website(website);
        var normalizedName = Name(name);
        var byWebsite = stored.Where(s => storedWebsite(s) == normalizedWebsite).ToList();
        if (byWebsite.Count == 1)
            return byWebsite[0];
        var named = byWebsite.Where(s => storedName(s) == normalizedName).ToList();
        if (named.Count == 1)
            return named[0];
        var byName = stored.Where(s => storedName(s) == normalizedName && storedCatalogs(s).Any(catalogs.Contains)).ToList();
        return byName.Count == 1 ? byName[0] : null;
    }
}
