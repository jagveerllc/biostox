using System.Globalization;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Follows;
using Biostox.Application.Markets;
using Biostox.Application.Programs;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Jagveer.Platform.Runtime.Database;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace Biostox.Infrastructure.Follows;

/// <summary>
/// New in SQL. Every query reads developments first seen after the window start that match any follow, as one
/// predicate: structure, company and domain follows are one overlap test on the row's <c>FacetKeys</c>, subject
/// follows one hashed lookup in <c>DevelopmentSubjects</c>, and each followed view is Explore's own WHERE clause
/// (<see cref="ExploreReader.Sql"/>) without its time window. Per-follow counts and each item's follows are computed
/// from the matching rows only.
/// <para>
/// Each read is bounded: it first finds the floor, the oldest of the window's newest <see cref="FeedCriteria.ScanLimit"/>
/// non-historical developments (from where the read starts), ordered by <c>(FirstSeenAt desc, Id)</c>, and
/// reads nothing older. Matching a followed view's text search has to read each row it tests, so without the floor a
/// year-long window cost ten times a month-long one.
/// </para>
/// </summary>
public sealed class FeedReader(IntelligenceDbContext db) : IFeedReader
{
    private static readonly ListOrder<DueRow> Soonest = ListOrder<DueRow>.By(r => r.Due).ThenBy(r => r.Id);
    private static readonly ListOrder<DueRow> Latest = ListOrder<DueRow>.ByDescending(r => r.Due).ThenBy(r => r.Id);
    private static readonly ListOrder<DueRow> StoppedLast = ListOrder<DueRow>.ByDescending(r => r.StoppedAt!.Value).ThenBy(r => r.Id);

    public async Task<FeedPage> PageAsync(FeedCriteria criteria, FeedPosition? after, int take, CancellationToken cancellationToken)
    {
        var q = await SqlAsync(criteria, cancellationToken);
        var floor = await FloorAsync(criteria, after, cancellationToken);
        var where = q.Where(floor?.Position);
        if (after is not null)
            where += $" AND {q.Below(after)}";
        var query = $"""
            SELECT {ExploreReader.CardRow.Columns}, d."FirstSeenAt", {q.FollowIds()} AS "FollowIds"
            FROM "Developments" d
            WHERE {where}
            ORDER BY d."FirstSeenAt" DESC, d."Id" ASC
            LIMIT {q.Sql.Add(take + 1, NpgsqlDbType.Integer)}
            """;
        var rows = await db.Database.SqlQueryRaw<FeedRow>(query, q.Sql.Parameters).ToListAsync(cancellationToken);
        var items = rows.Take(take).Select(r => new FeedItem(r.ToCard(), r.FirstSeenAt, r.FollowIds)).ToList();
        var next = rows.Count > take ? new FeedPosition(items[^1].FirstSeenAt, items[^1].Card.Id)
            : floor is { More: true } ? floor.Position
            : null;
        return new FeedPage(items, next);
    }

    public async Task<FeedCounts> CountsAsync(FeedCriteria criteria, CancellationToken cancellationToken)
    {
        var q = await SqlAsync(criteria, cancellationToken);
        var floor = await FloorAsync(criteria, null, cancellationToken);
        var parts = new List<string> { """SELECT 'total' AS "Key", count(*)::int AS "Count" FROM m""" };
        if (q.FacetKeys.Length > 0)
            parts.Add($"""SELECT k, count(*)::int FROM m, unnest(m."FacetKeys") k WHERE k = ANY({q.FacetKeysParameter}) GROUP BY k""");
        if (q.SubjectIds.Length > 0)
            parts.Add($"""
                SELECT 'subject:' || ds."SubjectId", count(DISTINCT ds."DevelopmentId")::int
                FROM "DevelopmentSubjects" ds JOIN m ON m."Id" = ds."DevelopmentId"
                WHERE ds."SubjectId" = ANY({q.SubjectIdsParameter}) GROUP BY ds."SubjectId"
                """);
        if (q.Views.Count > 0)
            parts.Add("""SELECT 'view:' || u.n, count(*)::int FROM m, unnest(m."Views") WITH ORDINALITY AS u(matched, n) WHERE u.matched GROUP BY u.n""");
        // Each view is tested once, while the row is read; testing them again on the matching rows read the table twice.
        var views = q.Views.Count > 0 ? $""", ARRAY[{string.Join(", ", q.Views.Select(v => $"coalesce({v.Where}, false)"))}] AS "Views" """ : "";
        var query = $"""
            WITH m AS MATERIALIZED (SELECT d."Id", d."FacetKeys"{views} FROM "Developments" d WHERE {q.Where(floor?.Position)})
            {string.Join("\nUNION ALL\n", parts)}
            """;
        var rows = await db.Database.SqlQueryRaw<KeyCount>(query, q.Sql.Parameters).ToListAsync(cancellationToken);

        var byFollow = new Dictionary<Guid, int>();
        var total = 0;
        foreach (var row in rows)
        {
            if (row.Key == "total")
                total = row.Count;
            else if (row.Key.StartsWith("view:", StringComparison.Ordinal))
                byFollow[q.Views[int.Parse(row.Key[5..], System.Globalization.CultureInfo.InvariantCulture) - 1].FollowId] = row.Count;
            else if (row.Key.StartsWith("subject:", StringComparison.Ordinal))
                byFollow[q.SubjectFollows[row.Key[8..]]] = row.Count;
            else
                byFollow[q.FacetFollows[row.Key]] = row.Count;
        }
        return new FeedCounts(total, byFollow.Where(p => p.Value > 0).ToDictionary(), floor is { More: true } ? floor.Position.FirstSeenAt : null);
    }

    public async Task<int> CountAsync(FeedCriteria criteria, int cap, CancellationToken cancellationToken)
    {
        var q = await SqlAsync(criteria, cancellationToken);
        var floor = await FloorAsync(criteria, null, cancellationToken);
        var query = $"""
            SELECT count(*)::int AS "Value" FROM (
                SELECT 1 FROM "Developments" d WHERE {q.Where(floor?.Position)} LIMIT {q.Sql.Add(cap, NpgsqlDbType.Integer)}) x
            """;
        var counts = await db.Database.SqlQueryRaw<int>(query, q.Sql.Parameters).ToListAsync(cancellationToken);
        return counts.Single();
    }

    public async Task<ChangePage> ChangePageAsync(FeedCriteria criteria, int take, CancellationToken cancellationToken)
    {
        var rows = await ChangesAsync(criteria, take + 1, cancellationToken);
        if (rows.Count > take)
            return new ChangePage(rows.Take(take).ToList(), new FeedPosition(rows[take - 1].LatestAt, rows[take - 1].Card.Id));

        // A sparse set of follows can leave even an entire scan empty. Continue at the last candidate examined.
        var q = await SqlAsync(criteria, cancellationToken);
        var floorQuery = $"""
            SELECT c."DetectedAt" AS "FirstSeenAt", c."DevelopmentId" AS "Id" FROM ({q.ChangeCandidates()}) c
            ORDER BY c."DetectedAt" DESC, c."DevelopmentId"
            OFFSET {q.Sql.Add(criteria.ScanLimit - 1, NpgsqlDbType.Integer)} LIMIT 2
            """;
        var floor = await db.Database.SqlQueryRaw<FloorRow>(floorQuery, q.Sql.Parameters).ToListAsync(cancellationToken);
        return new ChangePage(rows, floor.Count == 2 ? new FeedPosition(floor[0].FirstSeenAt, floor[0].Id) : null);
    }

    public async Task<IReadOnlyList<FeedChange>> ChangesAsync(FeedCriteria criteria, int take, CancellationToken cancellationToken)
    {
        var q = await SqlAsync(criteria, cancellationToken);
        var query = $"""
            WITH {q.ChangedCte(criteria.ScanLimit)}
            SELECT {ExploreReader.CardRow.Columns}, x."LatestAt", {q.FollowIds()} AS "FollowIds"
            FROM x JOIN "Developments" d ON d."Id" = x."DevelopmentId"
            WHERE {q.Match(orWatched: true)}
            ORDER BY x."LatestAt" DESC, d."Id" ASC
            LIMIT {q.Sql.Add(take, NpgsqlDbType.Integer)}
            """;
        var rows = await db.Database.SqlQueryRaw<ChangeRow>(query, q.Sql.Parameters).ToListAsync(cancellationToken);
        if (rows.Count == 0)
            return [];

        var ids = rows.Select(r => r.Id).ToList();
        var after = criteria.After.ToUniversalTime();
        var inWindow = db.DevelopmentChanges.AsNoTracking().Where(c => ids.Contains(c.DevelopmentId) && c.DetectedAt > after);
        if (criteria.UpTo is { } end)
        {
            var upTo = end.ToUniversalTime();
            inWindow = inWindow.Where(c => c.DetectedAt <= upTo);
        }
        if (criteria.Reviewer is { } reader)
            inWindow = inWindow.Where(c => !db.FeedReviews.Any(r => r.WorkspaceId == reader.WorkspaceId && r.UserId == reader.UserId &&
                r.DevelopmentId == c.DevelopmentId && r.IsChange && r.ReviewedThrough >= c.DetectedAt));
        var changes = (await inWindow
                .OrderByDescending(c => c.DetectedAt).ThenByDescending(c => c.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.DevelopmentId);
        return rows.Select(r => new FeedChange(r.ToCard(), r.LatestAt,
                q.Watched.TryGetValue(r.Id, out var watch) ? [.. r.FollowIds, watch] : r.FollowIds,
                changes[r.Id].Take(MaxChangesPerDevelopment).Select(c => new DevelopmentChangeView(c.Field, c.Before, c.After, c.DetectedAt)).ToList()))
            .ToList();
    }

    public async Task<int> ChangedCountAsync(FeedCriteria criteria, int cap, CancellationToken cancellationToken)
    {
        var q = await SqlAsync(criteria, cancellationToken);
        var query = $"""
            WITH {q.ChangedCte(criteria.ScanLimit)}
            SELECT count(*)::int AS "Value" FROM (
                SELECT 1 FROM x JOIN "Developments" d ON d."Id" = x."DevelopmentId" WHERE {q.Match(orWatched: true)}
                LIMIT {q.Sql.Add(cap, NpgsqlDbType.Integer)}) y
            """;
        return (await db.Database.SqlQueryRaw<int>(query, q.Sql.Parameters).ToListAsync(cancellationToken)).Single();
    }

    public async Task<ReadoutPage> ReadoutsAsync(ReadoutQuery query, CancellationToken cancellationToken)
    {
        var criteria = await WithNamesAsync(new FeedCriteria(DateTimeOffset.UnixEpoch, query.Follows ?? []), cancellationToken);
        var q = new FeedSql(criteria);
        var sql = q.Sql;
        string Text(DateOnly day, string format) => sql.Add(day.ToString(format, CultureInfo.InvariantCulture), NpgsqlDbType.Text);
        string Statuses(IEnumerable<string> statuses) => sql.Add(statuses.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
        // Registry dates are 2027-03 or 2027-03-31; a month-only date counts in the window's first month, and hasn't
        // passed before its month has.
        var from = Text(query.From, "yyyy-MM-dd");
        var month = Text(query.From, "yyyy-MM");
        var until = Text(query.Until, "yyyy-MM-dd");
        var due = $"""d."Due" >= {month} AND d."Due" <= {until} AND (d."Due" >= {from} OR d."Due" = {month})""";
        var passed = $"""{due} AND d."Due" <> {until} AND d."Due" <> {Text(query.Until, "yyyy-MM")}""";
        const string status = """d."Facts"->>'status'""";
        const string reached = """d."Facts"->>'primaryCompletionDateType' IS NOT DISTINCT FROM 'ACTUAL'""";
        var (list, order) = query.List switch
        {
            ReadoutList.Upcoming => ($"{due} AND {status} = ANY({Statuses(PipelineStatus.Active)})", Soonest),
            ReadoutList.Overdue => ($"{passed} AND NOT ({reached}) AND {status} = ANY({Statuses(PipelineStatus.Active)})", Latest),
            ReadoutList.AwaitingResults => (
                $"""{passed} AND {reached} AND {status} = ANY({Statuses([.. PipelineStatus.Active, .. PipelineStatus.Completed])}) AND (d."Facts"->>'hasResults') IS DISTINCT FROM 'true'""",
                Latest),
            ReadoutList.Stopped => ($"stop.at IS NOT NULL AND {status} = ANY({Statuses(PipelineStatus.Stopped)})", StoppedLast),
            ReadoutList.FdaDates => ($"""d."Kind" = '{nameof(DevelopmentKind.FdaDate)}' AND {due} AND {status} IS DISTINCT FROM '{FdaDates.Decided}'""", Soonest),
            _ => throw new ArgumentOutOfRangeException(nameof(query), query.List, "Unknown list.")
        };
        var stop = query.List == ReadoutList.Stopped
            ? $"""
              JOIN (SELECT c."DevelopmentId", max(c."DetectedAt") AS at FROM "DevelopmentChanges" c
                    WHERE c."DetectedAt" >= {sql.Add(query.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), NpgsqlDbType.TimestampTz)}
                      AND c."Field" = 'status' AND c."After" = ANY({Statuses(PipelineStatus.Stopped)})
                    GROUP BY c."DevelopmentId") stop ON stop."DevelopmentId" = d."Id"
              """
            : "CROSS JOIN (SELECT NULL::timestamptz AS at) stop";
        var filters = sql.Where(query.Filters.AnyTime() with { Kinds = null, Study = query.List == ReadoutList.FdaDates ? null : query.Filters.Study });
        var following = query.Follows is null ? "true" : q.Match(orWatched: true);
        // The page is chosen on the index of due dates; only its rows are read whole.
        var listed = $"""
            SELECT d."Id", d."Due", stop.at AS "StoppedAt", count(*) OVER ()::int AS "Total"
            FROM "Developments" d {stop}
            WHERE {list} AND {filters} AND {following}
            """;
        var page = await order.PageAsync(db.Database.SqlQueryRaw<DueRow>(listed, sql.Parameters), query.Cursor, query.Limit, cancellationToken);

        q = new FeedSql(criteria);
        var whole = $"""
            SELECT d."Id", d."Title", d."EventDate", d."Facts"::text AS "FactsJson", d."Companies",
                {(query.Follows is null ? "ARRAY[]::uuid[]" : q.FollowIds())} AS "FollowIds"
            FROM "Developments" d WHERE d."Id" = ANY({q.Sql.Add(page.Items.Select(r => r.Id).ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text)})
            """;
        var records = await db.Database.SqlQueryRaw<ReadoutSqlRow>(whole, q.Sql.Parameters).ToDictionaryAsync(r => r.Id, cancellationToken);
        var rows = page.Items.Where(r => records.ContainsKey(r.Id)).Select(due =>
        {
            var r = records[due.Id];
            return new ReadoutRow(new FactRecord(r.Id, r.Title, r.EventDate, r.FactsJson), r.Companies,
                q.Watched.TryGetValue(r.Id, out var watch) ? [.. r.FollowIds, watch] : r.FollowIds, due.StoppedAt);
        }).ToList();
        return new ReadoutPage(page.Items.FirstOrDefault()?.Total ?? 0, rows, page.NextCursor);
    }

    /// <summary>The follows as SQL. The text a followed view searches for finds the other names of what it names too, as in Explore.</summary>
    private async Task<FeedSql> SqlAsync(FeedCriteria criteria, CancellationToken cancellationToken) =>
        new(await WithNamesAsync(criteria, cancellationToken));

    private async Task<FeedCriteria> WithNamesAsync(FeedCriteria criteria, CancellationToken cancellationToken)
    {
        var follows = new List<FeedFollow>(criteria.Follows.Count);
        foreach (var follow in criteria.Follows)
            follows.Add(follow.View is null ? follow : follow with { View = await db.WithNamesAsync(follow.View, cancellationToken) });
        return criteria with { Follows = follows };
    }

    /// <summary>A changed development lists at most this many of its changes in the window, the newest.</summary>
    public const int MaxChangesPerDevelopment = 10;

    /// <summary>
    /// The oldest development a read examines: the <see cref="FeedCriteria.ScanLimit"/>th of the window, newest first,
    /// from <paramref name="start"/> (exclusive) or the newest. Null when the window holds no more than that, so the
    /// read needs no floor; <see cref="Floor.More"/> says whether anything older is left in the window.
    /// </summary>
    private async Task<Floor?> FloorAsync(FeedCriteria criteria, FeedPosition? start, CancellationToken cancellationToken)
    {
        var sql = new ExploreReader.Sql();
        var where = $"""NOT d."IsBackfill" AND d."FirstSeenAt" > {sql.Add(criteria.After.ToUniversalTime(), NpgsqlDbType.TimestampTz)}""";
        where += " AND " + Unreviewed(sql, criteria.Reviewer, false);
        if (criteria.UpTo is { } upTo)
            where += $""" AND d."FirstSeenAt" <= {sql.Add(upTo.ToUniversalTime(), NpgsqlDbType.TimestampTz)}""";
        if (start is not null)
            where += $" AND {Below(sql, start)}";
        var query = $"""
            SELECT d."FirstSeenAt", d."Id" FROM "Developments" d
            WHERE {where}
            ORDER BY d."FirstSeenAt" DESC, d."Id" ASC
            OFFSET {sql.Add(criteria.ScanLimit - 1, NpgsqlDbType.Integer)} LIMIT 2
            """;
        var rows = await db.Database.SqlQueryRaw<FloorRow>(query, sql.Parameters).ToListAsync(cancellationToken);
        return rows.Count == 2 ? new Floor(new FeedPosition(rows[0].FirstSeenAt, rows[0].Id), More: true) : null;
    }

    /// <summary>Rows after <paramref name="position"/> in New's order (<c>FirstSeenAt desc, Id asc</c>).</summary>
    private static string Below(ExploreReader.Sql sql, FeedPosition position)
    {
        var at = sql.Add(position.FirstSeenAt.ToUniversalTime(), NpgsqlDbType.TimestampTz);
        var id = sql.Add(position.Id, NpgsqlDbType.Text);
        return $"(d.\"FirstSeenAt\" < {at} OR (d.\"FirstSeenAt\" = {at} AND d.\"Id\" > {id}))";
    }

    /// <summary>Rows up to and including <paramref name="position"/> in New's order.</summary>
    private static string AtOrAbove(ExploreReader.Sql sql, FeedPosition position)
    {
        var at = sql.Add(position.FirstSeenAt.ToUniversalTime(), NpgsqlDbType.TimestampTz);
        var id = sql.Add(position.Id, NpgsqlDbType.Text);
        return $"(d.\"FirstSeenAt\" > {at} OR (d.\"FirstSeenAt\" = {at} AND d.\"Id\" <= {id}))";
    }

    private sealed record Floor(FeedPosition Position, bool More);

    /// <summary>Filter each stream independently, and only when reading a personal review queue.</summary>
    private static string Unreviewed(ExploreReader.Sql sql, FeedReviewer? reviewer, bool changes)
    {
        if (reviewer is null)
            return "true";
        var match = changes
            ? """r."IsChange" AND r."DevelopmentId" = ch."DevelopmentId" AND r."ReviewedThrough" >= ch."DetectedAt" """
            : """NOT r."IsChange" AND r."DevelopmentId" = d."Id" AND r."ReviewedThrough" >= d."FirstSeenAt" """;
        return $"""
            NOT EXISTS (SELECT 1 FROM "FeedReviews" r
                WHERE r."WorkspaceId" = {sql.Add(reviewer.WorkspaceId, NpgsqlDbType.Uuid)}
                  AND r."UserId" = {sql.Add(reviewer.UserId, NpgsqlDbType.Uuid)} AND {match})
            """;
    }

    private sealed class FeedSql
    {
        private readonly FeedReviewer? _reviewer;
        private readonly FeedPosition? _changeAfter;

        public FeedSql(FeedCriteria criteria)
        {
            _reviewer = criteria.Reviewer;
            _changeAfter = criteria.ChangeAfter;
            After = Sql.Add(criteria.After.ToUniversalTime(), NpgsqlDbType.TimestampTz);
            UpTo = criteria.UpTo is { } upTo ? Sql.Add(upTo.ToUniversalTime(), NpgsqlDbType.TimestampTz) : null;
            foreach (var follow in criteria.Follows)
            {
                switch (follow.Kind)
                {
                    case FollowKind.Structure:
                        FacetFollows[Development.StructureFacet + follow.TargetId] = follow.Id;
                        break;
                    case FollowKind.Company:
                        FacetFollows[Development.CompanyFacet + follow.TargetId] = follow.Id;
                        break;
                    case FollowKind.Domain:
                        FacetFollows[Development.DomainFacet + follow.TargetId] = follow.Id;
                        break;
                    case FollowKind.Subject:
                        SubjectFollows[follow.TargetId] = follow.Id;
                        break;
                    case FollowKind.View when follow.View is not null:
                        Views.Add(new ViewMatch(follow.Id, Sql.Add(follow.Id, NpgsqlDbType.Uuid), Sql.Where(follow.View.AnyTime())));
                        break;
                    case FollowKind.Program when ProgramRegistry.Find(follow.TargetId) is { } program:
                        // Like a saved view, a reviewed program matches both new records and later changes.
                        var ids = Sql.Add(ProgramRegistry.RecordIds(program), NpgsqlDbType.Array | NpgsqlDbType.Text);
                        Views.Add(new ViewMatch(follow.Id, Sql.Add(follow.Id, NpgsqlDbType.Uuid), $"d.\"Id\" = ANY({ids})"));
                        break;
                    case FollowKind.Development:
                        Watched[follow.TargetId] = follow.Id;
                        break;
                }
            }
            WatchedParameter = Sql.Add(Watched.Keys.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
            FacetKeys = FacetFollows.Keys.ToArray();
            SubjectIds = SubjectFollows.Keys.ToArray();
            FacetKeysParameter = Sql.Add(FacetKeys, NpgsqlDbType.Array | NpgsqlDbType.Text);
            FacetIdsParameter = Sql.Add(FacetKeys.Select(k => FacetFollows[k]).ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Uuid);
            SubjectIdsParameter = Sql.Add(SubjectIds, NpgsqlDbType.Array | NpgsqlDbType.Text);
            SubjectFollowIdsParameter = Sql.Add(SubjectIds.Select(s => SubjectFollows[s]).ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Uuid);
        }

        public ExploreReader.Sql Sql { get; } = new();
        public string After { get; }

        /// <summary>The window's inclusive end (<see cref="FeedCriteria.UpTo"/>), or null when it is open.</summary>
        public string? UpTo { get; }

        /// <summary><paramref name="column"/> in the window: after <see cref="After"/>, and at or before <see cref="UpTo"/>.</summary>
        public string Within(string column) => UpTo is null ? $"{column} > {After}" : $"{column} > {After} AND {column} <= {UpTo}";
        public Dictionary<string, Guid> FacetFollows { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Guid> SubjectFollows { get; } = new(StringComparer.Ordinal);
        public List<ViewMatch> Views { get; } = [];

        /// <summary>Watched developments (<c>development</c> follows): their id, and the follow's. New lists only their changes.</summary>
        public Dictionary<string, Guid> Watched { get; } = new(StringComparer.Ordinal);

        public string WatchedParameter { get; }
        public string[] FacetKeys { get; }
        public string[] SubjectIds { get; }
        public string FacetKeysParameter { get; }
        public string FacetIdsParameter { get; }
        public string SubjectIdsParameter { get; }
        public string SubjectFollowIdsParameter { get; }

        /// <summary>Rows after <paramref name="position"/> in New's order.</summary>
        public string Below(FeedPosition position) => FeedReader.Below(Sql, position);

        /// <summary>First seen in the window (no older than <paramref name="floor"/>), and matching at least one follow.</summary>
        public string Where(FeedPosition? floor = null)
        {
            var window = floor is null ? Within("d.\"FirstSeenAt\"") : $"{Within("d.\"FirstSeenAt\"")} AND {AtOrAbove(Sql, floor)}";
            return $"""NOT d."IsBackfill" AND {window} AND {Unreviewed(Sql, _reviewer, false)} AND {Match()}""";
        }

        /// <summary>Matching at least one follow (structure, company, domain, subject or view), whenever first seen.</summary>
        public string Match(bool orWatched = false)
        {
            var any = new List<string>();
            if (FacetKeys.Length > 0)
                any.Add($"d.\"FacetKeys\" && {FacetKeysParameter}");
            if (SubjectIds.Length > 0)
                any.Add($"d.\"Id\" IN (SELECT ds.\"DevelopmentId\" FROM \"DevelopmentSubjects\" ds WHERE ds.\"SubjectId\" = ANY({SubjectIdsParameter}))");
            any.AddRange(Views.Select(v => $"({v.Where})"));
            if (orWatched && Watched.Count > 0)
                any.Add($"d.\"Id\" = ANY({WatchedParameter})");
            return $"({(any.Count == 0 ? "false" : string.Join(" OR ", any))})";
        }

        /// <summary>
        /// The developments with changes in the window, each with its newest change's time, among the newest
        /// <paramref name="scanLimit"/> changes: a CTE named <c>x</c> (<c>"DevelopmentId"</c>, <c>"LatestAt"</c>).
        /// </summary>
        public string ChangedCte(int scanLimit)
        {
            // On subsequent pages, an older revision of a record already listed must not appear again.
            var deduplicate = _changeAfter is null ? "" : $"""
                WHERE NOT EXISTS (SELECT 1 FROM "DevelopmentChanges" newer
                    WHERE newer."DevelopmentId" = c."DevelopmentId" AND newer."DetectedAt" > c."DetectedAt"
                      AND {Within("newer.\"DetectedAt\"")})
                """;
            return $"""
                c AS ({ChangeCandidates()} LIMIT {Sql.Add(scanLimit, NpgsqlDbType.Integer)}),
                x AS (SELECT c."DevelopmentId", max(c."DetectedAt") AS "LatestAt" FROM c {deduplicate} GROUP BY c."DevelopmentId")
                """;
        }

        public string ChangeCandidates()
        {
            var position = "";
            if (_changeAfter is { } last)
            {
                var stamp = Sql.Add(last.FirstSeenAt.ToUniversalTime(), NpgsqlDbType.TimestampTz);
                var id = Sql.Add(last.Id, NpgsqlDbType.Text);
                position = $"""AND (ch."DetectedAt" < {stamp} OR (ch."DetectedAt" = {stamp} AND ch."DevelopmentId" > {id}))""";
            }
            // Changes to several fields in a single batch share one position, even at the scan boundary.
            return $"""
                SELECT DISTINCT ON (ch."DetectedAt", ch."DevelopmentId") ch."DevelopmentId", ch."DetectedAt"
                FROM "DevelopmentChanges" ch
                WHERE {Within("ch.\"DetectedAt\"")} {position} AND {Unreviewed(Sql, _reviewer, true)}
                ORDER BY ch."DetectedAt" DESC, ch."DevelopmentId"
                """;
        }

        /// <summary>The follows a row matches, as a uuid[].</summary>
        public string FollowIds()
        {
            var arrays = new List<string>();
            if (FacetKeys.Length > 0)
                arrays.Add($"ARRAY(SELECT f.id FROM unnest({FacetKeysParameter}, {FacetIdsParameter}) AS f(key, id) WHERE f.key = ANY(d.\"FacetKeys\"))");
            if (SubjectIds.Length > 0)
                arrays.Add($"""
                    ARRAY(SELECT DISTINCT f.id FROM unnest({SubjectIdsParameter}, {SubjectFollowIdsParameter}) AS f(key, id)
                          JOIN "DevelopmentSubjects" ds ON ds."SubjectId" = f.key WHERE ds."DevelopmentId" = d."Id")
                    """);
            if (Views.Count > 0)
                arrays.Add($"array_remove(ARRAY[{string.Join(", ", Views.Select(v => $"CASE WHEN {v.Where} THEN {v.Id} END"))}]::uuid[], NULL)");
            return arrays.Count == 0 ? "ARRAY[]::uuid[]" : string.Join(" || ", arrays);
        }
    }

    private sealed record ViewMatch(Guid FollowId, string Id, string Where);

    private sealed class FeedRow : ExploreReader.CardRow
    {
        public DateTimeOffset FirstSeenAt { get; init; }
        public Guid[] FollowIds { get; init; } = [];
    }

    private sealed class ChangeRow : ExploreReader.CardRow
    {
        public DateTimeOffset LatestAt { get; init; }
        public Guid[] FollowIds { get; init; } = [];
    }

    private sealed class ReadoutSqlRow
    {
        public string Id { get; init; } = "";
        public string Title { get; init; } = "";
        public DateOnly EventDate { get; init; }
        public string FactsJson { get; init; } = "{}";
        public string[] Companies { get; init; } = [];
        public Guid[] FollowIds { get; init; } = [];
    }

    /// <summary>A readout's place in its list, and how many the list has.</summary>
    private sealed class DueRow
    {
        public string Id { get; init; } = "";
        public string Due { get; init; } = "";
        public DateTimeOffset? StoppedAt { get; init; }
        public int Total { get; init; }
    }

    private sealed class FloorRow
    {
        public DateTimeOffset FirstSeenAt { get; init; }
        public string Id { get; init; } = "";
    }

    private sealed class KeyCount
    {
        public string Key { get; init; } = "";
        public int Count { get; init; }
    }
}
