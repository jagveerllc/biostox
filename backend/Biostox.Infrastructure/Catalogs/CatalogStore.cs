using System.Linq.Expressions;
using System.Text.Json;
using Biostox.Application.Catalogs;
using Biostox.Domain.Catalogs;
using Biostox.Infrastructure.Intelligence;
using Jagveer.Platform.Runtime.Database;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Biostox.Infrastructure.Catalogs;

/// <summary>
/// Catalogs' reads in SQL: the catalog filter and tag containment on
/// <c>CatalogMemberships</c>, the search on the generated <c>SearchVector</c> (prefix terms) or the trigram-indexed
/// name (substring). Hidden entries never reach a workspace.
/// </summary>
public sealed class CatalogStore(IntelligenceDbContext db) : ICatalogStore
{
    private static readonly ListOrder<CatalogEntry> ReviewedFirst = ListOrder<CatalogEntry>.By(x => x.Tier).ThenBy(x => x.SortName).ThenBy(x => x.Id);

    public async Task<CatalogItemsPage> PageAsync(CatalogCriteria criteria, string? cursor, int? limit, CancellationToken cancellationToken)
    {
        var page = await ReviewedFirst.PageAsync(Matching(criteria).AsNoTracking().Include(x => x.Memberships), cursor, limit, cancellationToken);
        return new CatalogItemsPage(await Matching(criteria).CountAsync(cancellationToken), page.Select(entry => CatalogRows.View(entry, curator: false)));
    }

    private IQueryable<CatalogEntry> Matching(CatalogCriteria criteria)
    {
        var sql = new CatalogSql();
        var query = $"""SELECT i.* FROM "CatalogItems" i WHERE {sql.Where(criteria)}""";
        return db.CatalogItems.FromSqlRaw(query, sql.Parameters);
    }

    public async Task<CatalogFacets> FacetsAsync(CatalogCriteria criteria, CancellationToken cancellationToken)
    {
        var counts = await db.Database.SqlQueryRaw<KeyCount>(
            """
            SELECT m."CatalogId" AS "Key", count(*)::int AS "Count"
            FROM "CatalogMemberships" m JOIN "CatalogItems" i ON i."Id" = m."ItemId"
            WHERE NOT i."Hidden" GROUP BY m."CatalogId"
            """).ToDictionaryAsync(k => k.Key, k => k.Count, cancellationToken);
        var directory = await db.Database.SqlQueryRaw<DirectoryRow>(
            """SELECT count(*)::int AS "Entries", max(i."UpdatedAt") AS "UpdatedAt" FROM "CatalogItems" i WHERE NOT i."Hidden" """)
            .SingleAsync(cancellationToken);

        IReadOnlyList<CatalogTagCount> tags = [];
        if (criteria.Catalog is not null)
        {
            var tagSql = new CatalogSql();
            var search = tagSql.Search(criteria.Query);
            var tagQuery = $"""
                SELECT t AS "Key", count(*)::int AS "Count"
                FROM "CatalogMemberships" m JOIN "CatalogItems" i ON i."Id" = m."ItemId" CROSS JOIN LATERAL unnest(m."Tags") AS t
                WHERE m."CatalogId" = {tagSql.Add(criteria.Catalog, NpgsqlDbType.Text)} AND NOT i."Hidden" AND {search}
                GROUP BY t ORDER BY t COLLATE "C"
                """;
            tags = (await db.Database.SqlQueryRaw<KeyCount>(tagQuery, tagSql.Parameters).ToListAsync(cancellationToken))
                .Select(k => new CatalogTagCount(k.Key, k.Count, CatalogTags.Label(k.Key))).ToList();
        }

        var catalogs = CatalogDefinitions.All.Select(c => new CatalogSummary(c.Id, c.Name, c.Description, counts.GetValueOrDefault(c.Id))).ToList();
        return new CatalogFacets(catalogs, tags, directory.Entries, directory.UpdatedAt);
    }

    public async Task<CatalogItemView?> ItemAsync(string id, bool includeHidden, CancellationToken cancellationToken)
    {
        var entry = await db.CatalogItems.AsNoTracking().Include(x => x.Memberships)
            .SingleOrDefaultAsync(x => x.Id == id && (includeHidden || !x.Hidden), cancellationToken);
        return entry is null ? null : CatalogRows.View(entry, includeHidden);
    }

    public async Task<IReadOnlyList<CatalogItemView>> HiddenAsync(int take, CancellationToken cancellationToken)
    {
        var entries = await db.CatalogItems.AsNoTracking().Include(x => x.Memberships).Where(x => x.Hidden)
            .OrderBy(x => x.Tier).ThenBy(x => x.SortName).ThenBy(x => x.Id).Take(take).ToListAsync(cancellationToken);
        return entries.Select(e => CatalogRows.View(e, curator: true)).ToList();
    }

    public async Task<CatalogItemView?> SetHiddenAsync(string id, bool hidden, CancellationToken cancellationToken)
    {
        var entry = await db.CatalogItems.Include(x => x.Memberships).SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entry is null)
            return null;
        if (hidden)
            entry.Hide();
        else
            entry.Unhide();
        await db.SaveChangesAsync(cancellationToken);
        return CatalogRows.View(entry, curator: true);
    }

    private sealed class KeyCount
    {
        public string Key { get; init; } = "";
        public int Count { get; init; }
    }

    private sealed class DirectoryRow
    {
        public int Entries { get; init; }
        public DateTimeOffset? UpdatedAt { get; init; }
    }
}

/// <summary>Parameterized filter clauses over <c>"CatalogItems" i</c>.</summary>
internal sealed class CatalogSql
{
    private readonly List<NpgsqlParameter> _parameters = [];

    public object[] Parameters => _parameters.ToArray<object>();

    public string Add(object value, NpgsqlDbType type)
    {
        var name = "p" + _parameters.Count;
        _parameters.Add(new NpgsqlParameter(name, type) { Value = value });
        return "@" + name;
    }

    public string Where(CatalogCriteria criteria)
    {
        var clauses = new List<string> { "NOT i.\"Hidden\"" };
        if (criteria.Catalog is not null)
        {
            var membership = $"m.\"ItemId\" = i.\"Id\" AND m.\"CatalogId\" = {Add(criteria.Catalog, NpgsqlDbType.Text)}";
            if (criteria.Tags.Count > 0)
                membership += $" AND m.\"Tags\" @> {Add(criteria.Tags.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text)}";
            clauses.Add($"EXISTS (SELECT 1 FROM \"CatalogMemberships\" m WHERE {membership})");
        }
        clauses.Add(Search(criteria.Query));
        return string.Join(" AND ", clauses);
    }

    /// <summary>Every search word as a word prefix anywhere in the entry, or the whole search inside its name.</summary>
    public string Search(string? query)
    {
        if (query is null)
            return "true";
        var name = $"i.\"Name\" ILIKE {Add(CatalogSearch.NamePattern(query), NpgsqlDbType.Text)} ESCAPE '\\'";
        var terms = CatalogSearch.Terms(query);
        if (terms.Count == 0)
            return name;
        return $"(i.\"SearchVector\" @@ to_tsquery('simple'::regconfig, {Add(CatalogSearch.TsQuery(terms), NpgsqlDbType.Text)}) OR {name})";
    }
}

/// <summary>Mapping and shared write helpers for <see cref="CatalogEntry"/> rows.</summary>
internal static class CatalogRows
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Serializes writers of catalog entries (seed import, approvals, bio.tools) so identities stay single.</summary>
    public static Task LockAsync(IntelligenceDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('biostox:catalog-items', 0))", ct);

    public static CatalogItemView View(CatalogEntry entry, bool curator) => new(
        entry.Id, entry.Name, entry.Description, entry.Website, entry.Organization, entry.License, entry.Origin,
        entry.Memberships.OrderBy(m => m.Ordinal).Select(m => new CatalogMembershipView(m.CatalogId, m.Tags, CatalogTags.Labels(m.Tags))).ToList(),
        JsonSerializer.Deserialize<List<CatalogSourceView>>(entry.Sources, Json) ?? [],
        entry.Enrichment is null ? null : JsonSerializer.Deserialize<CatalogEnrichmentView>(entry.Enrichment, Json),
        curator ? entry.Hidden : null);

    public static string Sources(IEnumerable<CatalogSourceView> sources) => JsonSerializer.Serialize(sources, Json);

    /// <summary>
    /// The stored entry that is the same tool as <paramref name="website"/> and <paramref name="name"/> listed in
    /// <paramref name="catalogs"/>, if any.
    /// </summary>
    public static async Task<string?> SameToolAsync(IntelligenceDbContext db, string website, string name, IReadOnlyCollection<string> catalogs,
        CancellationToken ct)
    {
        var normalizedWebsite = CatalogIdentity.Website(website);
        var normalizedName = CatalogIdentity.Name(name);
        var candidates = await IdentitiesAsync(db, x => x.NormalizedWebsite == normalizedWebsite || x.NormalizedName == normalizedName, ct);
        return CatalogIdentity.Match(candidates, website, name, catalogs, c => c.Website, c => c.Name, c => c.Catalogs)?.Id;
    }

    /// <summary>The identities of the stored entries <paramref name="filter"/> selects, hidden ones included.</summary>
    public static async Task<IReadOnlyList<Identity>> IdentitiesAsync(IntelligenceDbContext db, Expression<Func<CatalogEntry, bool>> filter,
        CancellationToken ct)
    {
        var rows = await db.CatalogItems.AsNoTracking().Where(filter)
            .Select(x => new { x.Id, x.Origin, x.NormalizedWebsite, x.NormalizedName, x.ExternalIds, x.Hidden,
                Catalogs = x.Memberships.Select(m => m.CatalogId).ToList() })
            .ToListAsync(ct);
        return rows.Select(r => new Identity(r.Id, r.Origin, r.NormalizedWebsite, r.NormalizedName, r.Catalogs, ExternalIdsOf(r.ExternalIds), r.Hidden))
            .ToList();
    }

    private static Dictionary<string, string> ExternalIdsOf(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)?
            .Where(p => p.Value.ValueKind == JsonValueKind.String).ToDictionary(p => p.Key, p => p.Value.GetString()!) ?? [];

    internal sealed record Identity(string Id, string Origin, string Website, string Name, IReadOnlyList<string> Catalogs,
        IReadOnlyDictionary<string, string> ExternalIds, bool Hidden);
}
