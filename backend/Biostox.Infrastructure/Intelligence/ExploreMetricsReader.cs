using System.Text.Json;
using Biostox.Application.Explore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NpgsqlTypes;

namespace Biostox.Infrastructure.Intelligence;

/// <summary>
/// The development store is shared public data. Access and filter validation always run before a cache lookup.
/// Budget in samples plus a fixed cost per query to bound even empty and very selective searches.
/// </summary>
internal sealed class ExploreMetricsCache() : MemoryCache(new MemoryCacheOptions { SizeLimit = 120_000 });

internal sealed class ExploreMetricsReader(IntelligenceDbContext db, ExploreMetricsCache cache) : IExploreMetricsReader
{
    public async Task<MetricSeries> ReadAsync(ExploreCriteria criteria, string lens, DateOnly today, CancellationToken cancellationToken)
    {
        var key = JsonSerializer.Serialize(new { criteria, lens, today });
        if (cache.TryGetValue(key, out MetricSeries? cached) && cached is not null)
            return cached;

        var sql = new ExploreReader.Sql();
        var groups = lens switch
        {
            QueryExploreMetrics.Domains => "d.\"Domains\"",
            ExploreTaxonomy.Globe => "d.\"CellKeys\"",
            ExploreTaxonomy.Markets => "d.\"Companies\"",
            ExploreTaxonomy.Network =>
                """ARRAY(SELECT DISTINCT ds."SubjectId" FROM "DevelopmentSubjects" ds WHERE ds."DevelopmentId" = d."Id")""",
            _ => StructureKeys(lens, sql)
        };
        // Network covers every result. A record without named subjects still contributes to the
        // summary and its date range, while unnest(keys) naturally contributes no subject groups.
        var scope = lens == ExploreTaxonomy.Network ? "true" : "cardinality(keys) > 0";
        // Resolve names for the ranked network groups in this query. Period rows carry only keys.
        var label = lens == ExploreTaxonomy.Network
            ? """CASE WHEN period IS NULL THEN (SELECT s."Label" FROM "Subjects" s WHERE s."Id" = t.k) END"""
            : "NULL::text";
        var limit = sql.Add(lens == ExploreTaxonomy.Network ? 1000 : QueryPlaces.MaxCells, NpgsqlDbType.Integer);
        var from = criteria.Since is { } since ? sql.Add(since, NpgsqlDbType.Date) : "min(day)";
        var end = criteria.Until is { } until && until < today ? until : today;
        var through = criteria.Since is null ? "max(day)" : $"greatest(max(day), {sql.Add(end, NpgsqlDbType.Date)})";
        // Periods work backwards from the last day. The first period may be shorter. The extra null company
        // is the only row used for record counts and award sums, even on a multi-issuer development. Likewise
        // the empty key contributes once to the lens summary, independently of how many groups one record has.
        var query = $"""
            WITH matches AS (
                SELECT d."EventDate" AS day, {groups} AS keys, d."Companies" AS companies,
                       d."Kind" = 'ResearchAward' AS award, d."SourceKey" AS source,
                       CASE WHEN d."Kind" = 'ResearchAward' AND jsonb_typeof(d."Facts"->'amount') = 'number'
                           THEN (d."Facts"->>'amount')::numeric END AS amount
                FROM "Developments" d WHERE {sql.Where(criteria)}),
            scoped AS MATERIALIZED (
                SELECT * FROM matches WHERE {scope}),
            bounds AS (
                SELECT {from} AS first, {through} AS last FROM scoped),
            calendar AS (
                SELECT first, last, (last - first + {QueryExploreMetrics.MaxPeriods}) / {QueryExploreMetrics.MaxPeriods} AS width,
                       (last - first + 1) / 2 AS half FROM bounds),
            ranked AS (
                SELECT k, count(*) AS n FROM scoped, unnest(keys) k GROUP BY k ORDER BY n DESC, k LIMIT {limit} + 1),
            picked AS (
                SELECT k FROM ranked ORDER BY n DESC, k LIMIT {limit}),
            expanded AS (
                SELECT m.*, p.k FROM scoped m, unnest(m.keys) AS keys(k) JOIN picked p USING (k)
                UNION ALL
                SELECT m.*, '' FROM scoped m),
            events AS (
                SELECT k, (last - day) / width AS period, day < first + half AS prior, day > last - half AS recent,
                       cardinality(companies) > 0 AS linked, award, source, amount, symbol
                FROM expanded CROSS JOIN calendar CROSS JOIN LATERAL unnest(array_prepend(NULL::text,companies)) symbol),
            totals AS (
                SELECT k, period,
                       count(*) FILTER (WHERE symbol IS NULL)::int AS "Activity",
                       count(*) FILTER (WHERE symbol IS NULL AND linked)::int AS "Linked",
                       count(DISTINCT symbol)::int AS "Companies",
                       count(*) FILTER (WHERE symbol IS NULL AND award)::int AS "Awards",
                       count(*) FILTER (WHERE symbol IS NULL AND award AND source = 'nih')::int AS "NihAwards",
                       count(*) FILTER (WHERE symbol IS NULL AND award AND source = 'nsf')::int AS "NsfAwards",
                       count(amount) FILTER (WHERE symbol IS NULL AND source = 'nih')::int AS "NihReported",
                       count(amount) FILTER (WHERE symbol IS NULL AND source = 'nsf')::int AS "NsfReported",
                       sum(amount) FILTER (WHERE symbol IS NULL AND source = 'nih') AS "NihUsd",
                       sum(amount) FILTER (WHERE symbol IS NULL AND source = 'nsf') AS "NsfUsd",
                       count(*) FILTER (WHERE symbol IS NULL AND recent)::int AS "Recent",
                       count(*) FILTER (WHERE symbol IS NULL AND prior)::int AS "Prior"
                FROM events GROUP BY GROUPING SETS ((k,period),(k)))
            SELECT t.*, k AS "Key", {label} AS "Label", coalesce(period,-1) AS "Bucket", first AS "First", last AS "Last", width AS "Width",
                   (SELECT count(*) > {limit} FROM ranked) AS "Truncated"
            FROM totals t CROSS JOIN calendar ORDER BY period, k
            """;
        var rows = await db.Database.SqlQueryRaw<Row>(query, sql.Parameters).ToListAsync(cancellationToken);
        var series = Series(rows);
        return cache.Set(key, series, new MemoryCacheEntryOptions()
            .SetAbsoluteExpiration(TimeSpan.FromMinutes(2)).SetSize(64 + rows.Count));
    }

    private static string StructureKeys(string lens, ExploreReader.Sql sql)
    {
        var ids = ExploreTaxonomy.Structures.Where(s => s.Lens == lens).Select(s => s.Id).ToArray();
        var parameter = sql.Add(ids, NpgsqlDbType.Array | NpgsqlDbType.Text);
        return $"""ARRAY(SELECT k FROM unnest(d."StructureIds") k WHERE k = ANY({parameter}))""";
    }

    private static MetricSeries Series(List<Row> rows)
    {
        if (rows.Count == 0)
            return new MetricSeries(null, [], false);
        var range = rows[0];
        var buckets = rows.ToLookup(x => x.Bucket);
        MetricFrame Frame(int bucket, DateOnly from, DateOnly through)
        {
            var group = buckets[bucket];
            var total = group.FirstOrDefault(x => x.Key == "") ?? new MetricSample();
            return new MetricFrame(from, through, total, group.Where(x => x.Key != "").ToArray());
        }

        var periods = new List<MetricFrame>();
        var span = range.Last.DayNumber - range.First.DayNumber;
        for (var i = span / range.Width; i >= 0; i--)
        {
            var end = range.Last.AddDays(-i * range.Width);
            var start = i == span / range.Width ? range.First : end.AddDays(1 - range.Width);
            periods.Add(Frame(i, start, end));
        }
        return new MetricSeries(Frame(-1, range.First, range.Last), periods, range.Truncated);
    }

    private sealed class Row : MetricSample
    {
        public DateOnly First { get; init; }
        public DateOnly Last { get; init; }
        public int Width { get; init; }
        public int Bucket { get; init; }
        public bool Truncated { get; init; }
    }
}
