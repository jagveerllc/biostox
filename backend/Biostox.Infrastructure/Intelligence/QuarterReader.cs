using System.Globalization;
using Biostox.Application.Explore;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace Biostox.Infrastructure.Intelligence;

internal sealed class QuarterReader(IntelligenceDbContext db) : IQuarterReader
{
    public async Task<QuarterActivity> ActivityAsync(ExploreCriteria criteria, QuarterWindow window, int take, CancellationToken cancellationToken)
    {
        var watched = await db.DevelopmentChanges.AsNoTracking().OrderBy(c => c.DetectedAt).Select(c => (DateTimeOffset?)c.DetectedAt)
            .FirstOrDefaultAsync(cancellationToken);
        return new QuarterActivity(watched is { } day ? DateOnly.FromDateTime(day.UtcDateTime) : null,
            await TalliesAsync(criteria, window, cancellationToken), await ListsAsync(criteria, window, take, cancellationToken));
    }

    private async Task<List<QuarterTally>> TalliesAsync(ExploreCriteria criteria, QuarterWindow window, CancellationToken cancellationToken)
    {
        var sql = new ExploreReader.Sql();
        var phases = sql.Add(StudyFilters.Phases.Select(f => Development.StudyFacet + f.Id).ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
        var text = $"""
            WITH {Events(sql, criteria, window)}
            SELECT now AS "Now", what AS "What", k AS "Key", count(*)::int AS "Count",
                count(*) FILTER (WHERE source = 'nih')::int AS "NihAwards", count(amount) FILTER (WHERE source = 'nih')::int AS "NihReported",
                sum(amount) FILTER (WHERE source = 'nih') AS "NihUsd",
                count(*) FILTER (WHERE source = 'nsf')::int AS "NsfAwards", count(amount) FILTER (WHERE source = 'nsf')::int AS "NsfReported",
                sum(amount) FILTER (WHERE source = 'nsf') AS "NsfUsd"
            FROM events CROSS JOIN LATERAL unnest(array_prepend('', keys)) k
            WHERE k = '' OR starts_with(k, {sql.Add(Development.KindFacet, NpgsqlDbType.Text)}) OR k = ANY({phases})
            GROUP BY now, what, k
            """;
        var rows = await db.Database.SqlQueryRaw<TallyRow>(text, sql.Parameters).ToListAsync(cancellationToken);
        return rows.Select(r => new QuarterTally(r.Now, Enum.Parse<QuarterEvent>(r.What), r.Key, r.Count,
            new FundingAmount(r.NihAwards, r.NihReported, r.NihUsd), new FundingAmount(r.NsfAwards, r.NsfReported, r.NsfUsd))).ToList();
    }

    private async Task<List<QuarterList>> ListsAsync(ExploreCriteria criteria, QuarterWindow window, int take, CancellationToken cancellationToken)
    {
        var sql = new ExploreReader.Sql();
        string Key(string key) => sql.Add(key, NpgsqlDbType.Text);
        var phase3 = Key(Development.StudyFacet + "Phase3");
        // The furthest along first: what a reader of the quarter looks for.
        var text = $"""
            WITH {Events(sql, criteria, window)},
            listed AS (
                SELECT "Id", day, keys, CASE
                    WHEN what <> '{nameof(QuarterEvent.New)}' THEN what
                    WHEN {Key(Development.KindFacet + nameof(DevelopmentKind.Approval))} = ANY(keys) THEN '{nameof(QuarterListKind.Approvals)}'
                    WHEN {phase3} = ANY(keys) THEN '{nameof(QuarterListKind.Phase3)}' END AS list,
                    CASE WHEN {phase3} = ANY(keys) THEN 3 WHEN {Key(Development.StudyFacet + "Phase2")} = ANY(keys) THEN 2
                         WHEN {Key(Development.StudyFacet + "Phase4")} = ANY(keys) THEN 1 ELSE 0 END AS rank
                FROM events WHERE now),
            ordered AS (
                SELECT *, row_number() OVER (PARTITION BY list ORDER BY rank DESC, day DESC, "Id") AS n, count(*) OVER (PARTITION BY list)::int AS total
                FROM listed WHERE list IS NOT NULL)
            SELECT o.list AS "List", o.total AS "Total", d."Id", d."Title", o.day AS "Date", o.keys AS "Keys",
                coalesce(d."Facts"->>'sponsor', d."Facts"->>'applicant') AS "Organization", d."Facts"->>'whyStopped' AS "WhyStopped"
            FROM ordered o JOIN "Developments" d ON d."Id" = o."Id" WHERE o.n <= {sql.Add(take, NpgsqlDbType.Integer)} ORDER BY o.list, o.n
            """;
        var rows = (await db.Database.SqlQueryRaw<ItemRow>(text, sql.Parameters).ToListAsync(cancellationToken)).ToLookup(r => Enum.Parse<QuarterListKind>(r.List));
        return Enum.GetValues<QuarterListKind>().Where(rows.Contains).Select(kind => new QuarterList(kind, rows[kind].First().Total,
            rows[kind].Select(r => new QuarterItem(r.Id, r.Title, r.Date, r.Organization, StudyFilters.PhasesOf(r.Keys),
                kind == QuarterListKind.Stopped ? r.WhyStopped : null)).ToList())).ToList();
    }

    public async Task<IReadOnlyList<QuarterNewcomers>> NewcomersAsync(ExploreCriteria criteria, QuarterWindow window, int take, CancellationToken cancellationToken)
    {
        var sql = new ExploreReader.Sql();
        var where = sql.Where(criteria with { Kinds = [nameof(DevelopmentKind.ClinicalStudy)], Until = window.Through });
        var own = sql.Add(new[] { criteria.Subject, criteria.With }.OfType<string>().ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
        SubjectKind[] kinds = [SubjectKind.Organization, SubjectKind.Intervention];
        var text = $"""
            WITH f AS MATERIALIZED (SELECT d."Id", d."EventDate" AS day FROM "Developments" d WHERE {where}),
            named AS (
                SELECT ds."SubjectId" AS subject, count(DISTINCT f."Id")::int AS studies FROM f JOIN "DevelopmentSubjects" ds ON ds."DevelopmentId" = f."Id"
                WHERE ds."SubjectId" <> ALL({own}) GROUP BY ds."SubjectId" HAVING min(f.day) >= {sql.Add(window.From, NpgsqlDbType.Date)}),
            ordered AS (
                SELECT s."Kind", s."Id", s."Label", studies, count(*) OVER (PARTITION BY s."Kind")::int AS total,
                       row_number() OVER (PARTITION BY s."Kind" ORDER BY studies DESC, s."Label", s."Id") AS n
                FROM named JOIN "Subjects" s ON s."Id" = named.subject
                WHERE s."Kind" = ANY({sql.Add(kinds.Select(k => k.ToString()).ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text)}) AND NOT {ExploreReader.Stoplisted(sql, "s")})
            SELECT "Kind", "Id", "Label", studies AS "Studies", total AS "Total" FROM ordered
            WHERE n <= {sql.Add(take, NpgsqlDbType.Integer)} ORDER BY "Kind", n
            """;
        var rows = (await db.Database.SqlQueryRaw<NewcomerRow>(text, sql.Parameters).ToListAsync(cancellationToken)).ToLookup(r => Enum.Parse<SubjectKind>(r.Kind));
        return kinds.Where(rows.Contains).Select(kind => new QuarterNewcomers(kind, rows[kind].First().Total,
            rows[kind].Select(r => new QuarterNewcomer(r.Id, r.Label, r.Studies)).ToList())).ToList();
    }

    /// <summary>
    /// The table <c>events</c>: what happened to the filtered records in the quarter (<c>now</c>) and in the one before, on which
    /// day. Days are text, because the registry gives some only as a month: that counts from the month's first day. A study
    /// that was suspended and then terminated stopped when it was suspended.
    /// </summary>
    private static string Events(ExploreReader.Sql sql, ExploreCriteria criteria, QuarterWindow window)
    {
        string Text(DateOnly day, string format) => sql.Add(day.ToString(format, CultureInfo.InvariantCulture), NpgsqlDbType.Text);
        string Day(DateOnly day) => sql.Add(day, NpgsqlDbType.Date);
        var where = sql.Where(criteria);
        var study = $"""d."FacetKeys" @> ARRAY[{sql.Add(Development.KindFacet + nameof(DevelopmentKind.ClinicalStudy), NpgsqlDbType.Text)}]""";
        var posted = $"""d."FacetKeys" @> ARRAY[{sql.Add(Development.StudyFacet + "ResultsPosted", NpgsqlDbType.Text)}]""";
        var stopped = sql.Add(PipelineStatus.Stopped.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
        var (first, now) = (Text(window.BeforeFrom, "yyyy-MM"), Text(window.From, "yyyy-MM"));
        var (end, last) = (Text(window.BeforeThrough, "yyyy-MM-dd"), Text(window.Through, "yyyy-MM-dd"));
        const string results = """d."Facts"->>'resultsFirstPostedDate'""";
        const string none = "NULL::text AS source, NULL::numeric AS amount";
        return $"""
            dated AS (
                SELECT d."Id", '{nameof(QuarterEvent.New)}' AS what, d."EventDate"::text AS day, d."FacetKeys" AS keys,
                    CASE WHEN d."Kind" = 'ResearchAward' THEN d."SourceKey" END AS source,
                    CASE WHEN d."Kind" = 'ResearchAward' AND jsonb_typeof(d."Facts"->'amount') = 'number' THEN (d."Facts"->>'amount')::numeric END AS amount
                FROM "Developments" d WHERE {where} AND d."EventDate" BETWEEN {Day(window.BeforeFrom)} AND {Day(window.Through)}
                UNION ALL
                SELECT d."Id", '{nameof(QuarterEvent.Completed)}', d."Due", d."FacetKeys", {none}
                FROM "Developments" d WHERE {where} AND {study} AND d."Due" >= {first} AND d."Due" <= {last}
                    AND d."Facts"->>'primaryCompletionDateType' = 'ACTUAL' AND d."Facts"->>'status' <> ALL({stopped})
                UNION ALL
                SELECT d."Id", '{nameof(QuarterEvent.Results)}', {results}, d."FacetKeys", {none}
                FROM "Developments" d WHERE {where} AND {posted} AND {results} >= {first} AND {results} <= {last}
                UNION ALL
                SELECT d."Id", '{nameof(QuarterEvent.Stopped)}', c.day, d."FacetKeys", {none}
                FROM "Developments" d JOIN (
                    SELECT c."DevelopmentId", (max(c."DetectedAt") AT TIME ZONE 'UTC')::date::text AS day FROM "DevelopmentChanges" c
                    WHERE c."DetectedAt" >= {sql.Add(window.BeforeFrom.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), NpgsqlDbType.TimestampTz)}
                        AND c."Field" = 'status' AND c."After" = ANY({stopped}) AND (c."Before" = ANY({stopped})) IS NOT TRUE
                    GROUP BY c."DevelopmentId", c."DetectedAt" >= {sql.Add(window.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), NpgsqlDbType.TimestampTz)}) c ON c."DevelopmentId" = d."Id"
                WHERE {where} AND d."Facts"->>'status' = ANY({stopped}) AND c.day <= {last}),
            events AS MATERIALIZED (
                SELECT *, day >= {now} AS now FROM dated WHERE day >= {now} OR day <= {end})
            """;
    }

    private sealed class TallyRow
    {
        public bool Now { get; init; }
        public string What { get; init; } = "";
        public string Key { get; init; } = "";
        public int Count { get; init; }
        public int NihAwards { get; init; }
        public int NihReported { get; init; }
        public decimal? NihUsd { get; init; }
        public int NsfAwards { get; init; }
        public int NsfReported { get; init; }
        public decimal? NsfUsd { get; init; }
    }

    private sealed class ItemRow
    {
        public string List { get; init; } = "";
        public int Total { get; init; }
        public string Id { get; init; } = "";
        public string Title { get; init; } = "";
        public string Date { get; init; } = "";
        public string[] Keys { get; init; } = [];
        public string? Organization { get; init; }
        public string? WhyStopped { get; init; }
    }

    private sealed class NewcomerRow
    {
        public string Kind { get; init; } = "";
        public string Id { get; init; } = "";
        public string Label { get; init; } = "";
        public int Studies { get; init; }
        public int Total { get; init; }
    }
}
