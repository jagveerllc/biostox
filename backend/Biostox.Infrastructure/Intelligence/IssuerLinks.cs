using Biostox.Application.Explore;
using Biostox.Domain;
using Biostox.Domain.Intelligence;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Intelligence;

/// <summary>
/// Reconciles stored developments with stored issuers by alias (basis <c>alias</c>, as ingestion links the records it
/// writes): a development is linked to an issuer when one of its organizations in an issuer relation
/// (<see cref="DevelopmentRows.IssuerRelations"/>) has one of the issuer's aliases as its normalized name.
/// SQL selects only changed edges, so an unchanged run materializes no developments.
/// The bundled curated records (source <c>curated</c>) keep only their reviewed links. Callers hold the write lock
/// in their own transaction.
/// </summary>
internal static class IssuerLinks
{
    /// <summary>Developments loaded and saved at a time.</summary>
    private const int Batch = 500;

    /// <summary>
    /// Adds and removes alias links to the issuers named by <paramref name="symbols"/> (every stored issuer when null) and
    /// returns how many developments gained a company.
    /// </summary>
    public static async Task<int> ReconcileAsync(IntelligenceDbContext db, IReadOnlyCollection<string>? symbols, CancellationToken ct)
    {
        var issuers = await (symbols is null ? db.Issuers : db.Issuers.Where(i => symbols.Contains(i.Symbol)))
            .AsNoTracking().Select(i => new { i.Symbol, i.Name, i.Aliases }).ToListAsync(ct);
        var pairs = issuers
            .SelectMany(i => i.Aliases.Select(a => (Alias: StoredText.Cut(SubjectKey.Normalize(a), Subject.MaxLabelLength), i.Symbol)))
            .Where(p => p.Alias.Length > 0)
            .Distinct()
            .ToList();
        if (issuers.Count == 0)
            return 0;

        var aliases = pairs.Select(p => p.Alias).ToArray();
        var aliasSymbols = pairs.Select(p => p.Symbol).ToArray();
        var relations = DevelopmentRows.IssuerRelations.ToArray();
        var organization = nameof(SubjectKind.Organization);
        var curated = ExploreSources.Curated;
        var scope = issuers.Select(i => i.Symbol).ToArray();
        var changes = await db.Database.SqlQuery<LinkChange>($"""
            WITH wanted AS (
                SELECT DISTINCT ON (ds."DevelopmentId", a.symbol)
                    ds."DevelopmentId", ds."Relation", s."Label", a.symbol AS "Symbol"
                FROM unnest({aliases}::text[], {aliasSymbols}::text[]) AS a(alias, symbol)
                JOIN "Subjects" s ON s."NormalizedLabel" = a.alias AND s."Kind" = {organization}
                JOIN "DevelopmentSubjects" ds ON ds."NameId" = s."Id" AND ds."Relation" = ANY({relations})
                JOIN "Developments" d ON d."Id" = ds."DevelopmentId" AND d."SourceKey" <> {curated}
                ORDER BY ds."DevelopmentId", a.symbol, ds."Relation", s."Label"
            )
            SELECT w."DevelopmentId", w."Symbol", w."Relation", w."Label"
            FROM wanted w
            WHERE NOT EXISTS (
                SELECT 1 FROM "DevelopmentIssuers" i
                WHERE i."DevelopmentId" = w."DevelopmentId" AND i."Symbol" = w."Symbol")
            UNION ALL
            SELECT i."DevelopmentId", i."Symbol", NULL, NULL
            FROM "DevelopmentIssuers" i
            WHERE i."Basis" = {IssuerBasis.Alias} AND i."Symbol" = ANY({scope})
                AND NOT EXISTS (
                    SELECT 1 FROM wanted w
                    WHERE w."DevelopmentId" = i."DevelopmentId" AND w."Symbol" = i."Symbol")
            """).ToListAsync(ct);
        if (changes.Count == 0)
            return 0;

        var names = await db.Issuers.AsNoTracking().ToDictionaryAsync(i => i.Symbol, i => i.Name, ct);
        var byDevelopment = changes.ToLookup(m => m.DevelopmentId, StringComparer.Ordinal);
        var linked = 0;
        foreach (var chunk in byDevelopment.Select(g => g.Key).Order(StringComparer.Ordinal).Chunk(Batch))
        {
            var labels = (await (from ds in db.DevelopmentSubjects
                                 join s in db.Subjects on ds.NameId equals s.Id
                                 where chunk.Contains(ds.DevelopmentId)
                                 orderby ds.NameId
                                 select new { ds.DevelopmentId, s.Label }).ToListAsync(ct))
                .ToLookup(s => s.DevelopmentId, s => s.Label);
            var developments = await db.Developments.Include(d => d.Issuers).Where(d => chunk.Contains(d.Id)).ToListAsync(ct);
            foreach (var development in developments)
            {
                var before = development.Companies.ToHashSet(StringComparer.Ordinal);
                var delta = byDevelopment[development.Id].ToDictionary(m => m.Symbol);
                var links = development.Issuers.Where(i => i.Basis == IssuerBasis.Alias && !delta.ContainsKey(i.Symbol))
                    .Select(i => new DevelopmentIssuer(i.Symbol, i.Role, i.SourceUrl, i.Locator, i.Basis))
                    .Concat(delta.Values.Where(m => m.Relation is not null)
                        .Select(m => new DevelopmentIssuer(m.Symbol, m.Relation!, development.Url,
                            StoredText.Cut($"{m.Relation}: {m.Label}", DevelopmentIssuer.MaxLocatorLength), IssuerBasis.Alias)))
                    .DistinctBy(i => i.Symbol)
                    .ToList();
                development.ReplaceIssuers(IssuerBasis.Alias, links);
                // Rebuild from current sources. Appending to the old index retains obsolete symbols and names.
                DevelopmentRows.Index(development, labels[development.Id], names);
                if (development.Companies.Any(c => !before.Contains(c)))
                    linked++;
            }
            await db.SaveChangesAsync(ct);
        }
        return linked;
    }

    private sealed class LinkChange
    {
        public string DevelopmentId { get; init; } = "";
        public string? Relation { get; init; }
        public string? Label { get; init; }
        public string Symbol { get; init; } = "";
    }
}
