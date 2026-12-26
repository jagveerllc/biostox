using Biostox.Application.Follows;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Jagveer.Platform.Contracts.Problems;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Biostox.Infrastructure.Follows;

/// <summary>
/// <see cref="IFollowStore"/> on the Intelligence context. Every query filters by workspace (and person, for
/// follows and markers) first. Adding a follow or a view counts against its limit under a transaction-scoped
/// advisory lock per list or per workspace, so concurrent requests can't pass it or race to a duplicate.
/// </summary>
public sealed class FollowStore(IntelligenceDbContext db) : IFollowStore
{
    // pg_advisory_xact_lock(int, int): a class id per kind of row, plus a hash of its owner.
    private const int FollowLockClass = 0x4258_0010;
    private const int ViewLockClass = 0x4258_0011;

    public async Task<IReadOnlyList<Follow>> FollowsAsync(Guid workspaceId, Guid? userId, CancellationToken cancellationToken) =>
        await db.Follows.AsNoTracking()
            .Where(f => f.WorkspaceId == workspaceId && (f.UserId == userId || f.UserId == null))
            .OrderByDescending(f => f.CreatedAt).ThenBy(f => f.Id)
            .ToListAsync(cancellationToken);

    public Task<IReadOnlyList<Follow>> AddFollowsAsync(Guid workspaceId, Guid? userId, IReadOnlyList<Follow> follows,
        CancellationToken cancellationToken) =>
        // Guid hashes are the same in every process (HashCode.Combine's aren't), so replicas share the lock.
        LockedAsync<IReadOnlyList<Follow>>(FollowLockClass, workspaceId.GetHashCode() ^ (userId ?? Guid.Empty).GetHashCode(), async () =>
        {
            var existing = await db.Follows.AsNoTracking().Where(f => f.WorkspaceId == workspaceId && f.UserId == userId)
                .ToDictionaryAsync(f => (f.TargetKind, f.TargetId), cancellationToken);
            var result = new List<Follow>(follows.Count);
            var added = new List<Follow>();
            foreach (var follow in follows)
            {
                if (follow.TargetKind == FollowKind.View)
                {
                    var currentName = Guid.TryParse(follow.TargetId, out var viewId)
                        ? await HoldViewAsync(db, workspaceId, viewId, cancellationToken) : null;
                    follow.Relabel(currentName ?? throw FollowTargetException.For(FollowKind.View));
                }
                if (existing.TryAdd((follow.TargetKind, follow.TargetId), follow))
                    added.Add(follow);
                result.Add(existing[(follow.TargetKind, follow.TargetId)]);
            }
            if (added.Count > 0 && existing.Count > Follow.MaxPerList)
                throw FollowLimitException.Create();
            db.Follows.AddRange(added);
            await db.SaveChangesAsync(cancellationToken);
            return result;
        }, cancellationToken);

    /// <summary>
    /// The view's current name, holding its row until the caller commits: a rename or delete that got there first is
    /// visible here, and a later one waits, so it reaches the follow or feed being added too. Null when the view is gone.
    /// </summary>
    internal static async Task<string?> HoldViewAsync(IntelligenceDbContext db, Guid workspaceId, Guid id, CancellationToken cancellationToken) =>
        (await db.Database.SqlQuery<string>(
            $"""SELECT "Name" AS "Value" FROM "SavedViews" WHERE "Id" = {id} AND "WorkspaceId" = {workspaceId} FOR SHARE""")
            .ToListAsync(cancellationToken)).SingleOrDefault();

    public async Task<bool> RemoveFollowAsync(Guid workspaceId, Guid? userId, Guid id, CancellationToken cancellationToken) =>
        await db.Follows.Where(f => f.Id == id && f.WorkspaceId == workspaceId && f.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken) > 0;

    public async Task<DateTimeOffset?> SeenUpToAsync(Guid workspaceId, Guid userId, CancellationToken cancellationToken) =>
        await db.FeedMarkers.AsNoTracking()
            .Where(m => m.WorkspaceId == workspaceId && m.UserId == userId)
            .Select(m => (DateTimeOffset?)m.SeenUpTo)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<DateTimeOffset> AdvanceSeenAsync(Guid workspaceId, Guid userId, DateTimeOffset upTo, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var stored = await db.Database.SqlQueryRaw<DateTimeOffset>(
            """
            WITH marker AS (
            INSERT INTO "FeedMarkers" ("WorkspaceId", "UserId", "SeenUpTo", "UpdatedAt")
            VALUES (@workspace, @user, LEAST(@upTo, COALESCE(GREATEST(
                (SELECT max("FirstSeenAt") FROM "Developments"), (SELECT max("DetectedAt") FROM "DevelopmentChanges")), @now)), @now)
            ON CONFLICT ("WorkspaceId", "UserId") DO UPDATE SET
                "SeenUpTo" = GREATEST("FeedMarkers"."SeenUpTo", EXCLUDED."SeenUpTo"),
                "UpdatedAt" = CASE WHEN EXCLUDED."SeenUpTo" > "FeedMarkers"."SeenUpTo" THEN EXCLUDED."UpdatedAt" ELSE "FeedMarkers"."UpdatedAt" END
            RETURNING "SeenUpTo"
            ), compact AS (
                DELETE FROM "FeedReviews" WHERE "WorkspaceId" = @workspace AND "UserId" = @user
                    AND "ReviewedThrough" <= (SELECT "SeenUpTo" FROM marker)
            )
            SELECT "SeenUpTo" AS "Value" FROM marker
            """,
            new NpgsqlParameter("workspace", workspaceId), new NpgsqlParameter("user", userId),
            new NpgsqlParameter("upTo", upTo.ToUniversalTime()), new NpgsqlParameter("now", now.ToUniversalTime()))
            .ToListAsync(cancellationToken);
        return stored.Single();
    }

    public Task<DateTimeOffset?> WatermarkAsync(CancellationToken cancellationToken) =>
        db.Database.SqlQueryRaw<DateTimeOffset?>(
            """
            SELECT GREATEST((SELECT max("FirstSeenAt") FROM "Developments"),
                (SELECT max("DetectedAt") FROM "DevelopmentChanges")) AS "Value"
            """).SingleAsync(cancellationToken);

    public async Task<bool> ReviewAsync(Guid workspaceId, Guid userId, string id, bool isChange, DateTimeOffset upTo,
        CancellationToken cancellationToken)
    {
        var stamp = upTo.ToUniversalTime();
        // Require the exact timestamp returned in New: an old tab cannot acknowledge a later change to the same id.
        return await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "FeedReviews" ("WorkspaceId", "UserId", "DevelopmentId", "IsChange", "ReviewedThrough")
            SELECT {workspaceId}, {userId}, {id}, {isChange}, {stamp}
            WHERE CASE WHEN {isChange}
                THEN EXISTS (SELECT 1 FROM "DevelopmentChanges" WHERE "DevelopmentId" = {id} AND "DetectedAt" = {stamp})
                ELSE EXISTS (SELECT 1 FROM "Developments" WHERE "Id" = {id} AND "FirstSeenAt" = {stamp} AND NOT "IsBackfill")
            END
            ON CONFLICT ("WorkspaceId", "UserId", "DevelopmentId", "IsChange") DO UPDATE SET
                "ReviewedThrough" = GREATEST("FeedReviews"."ReviewedThrough", EXCLUDED."ReviewedThrough")
            """, cancellationToken) == 1;
    }

    public async Task<IReadOnlyList<SavedView>> ViewsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        await db.SavedViews.AsNoTracking()
            .Where(v => v.WorkspaceId == workspaceId)
            .OrderBy(v => v.NormalizedName).ThenBy(v => v.Id)
            .ToListAsync(cancellationToken);

    public Task<SavedView?> ViewAsync(Guid workspaceId, Guid id, CancellationToken cancellationToken) =>
        db.SavedViews.SingleOrDefaultAsync(v => v.Id == id && v.WorkspaceId == workspaceId, cancellationToken);

    public Task AddViewAsync(SavedView view, CancellationToken cancellationToken) =>
        LockedAsync(ViewLockClass, view.WorkspaceId.GetHashCode(), async () =>
        {
            if (await db.SavedViews.AnyAsync(v => v.WorkspaceId == view.WorkspaceId && v.NormalizedName == view.NormalizedName,
                    cancellationToken))
                throw new ViewNameTakenException();
            if (await db.SavedViews.CountAsync(v => v.WorkspaceId == view.WorkspaceId, cancellationToken) >= SavedView.MaxPerWorkspace)
                throw ViewLimitException.Create();
            db.SavedViews.Add(view);
            await SaveViewAsync(cancellationToken);
            return true;
        }, cancellationToken);

    public Task UpdateViewAsync(SavedView view, CancellationToken cancellationToken) =>
        LockedAsync(ViewLockClass, view.WorkspaceId.GetHashCode(), async () =>
        {
            if (await db.SavedViews.AnyAsync(v => v.WorkspaceId == view.WorkspaceId && v.NormalizedName == view.NormalizedName && v.Id != view.Id,
                    cancellationToken))
                throw new ViewNameTakenException();
            try
            {
                await SaveViewAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new RuleException(404, "Saved view not found");
            }
            // A concurrent rename can commit before this request acquires the lock. When only the
            // query changed, EF leaves the database name alone. Use that name for followers and the response.
            await db.Entry(view).ReloadAsync(cancellationToken);
            if (db.Entry(view).State == EntityState.Detached)
                throw new RuleException(404, "Saved view not found");
            await db.Follows
                .Where(f => f.WorkspaceId == view.WorkspaceId && f.TargetKind == FollowKind.View && f.TargetId == view.Id.ToString())
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.Label, view.Name), cancellationToken);
            return true;
        }, cancellationToken);

    /// <summary>
    /// Deletes the view, then its follows and feeds. Deleting the row first waits for any follow or feed of it still being
    /// added (<see cref="HoldViewAsync"/>), and the next statements then see it too, so none is left behind.
    /// </summary>
    public Task DeleteViewAsync(SavedView view, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.SavedViews.Where(v => v.Id == view.Id && v.WorkspaceId == view.WorkspaceId).ExecuteDeleteAsync(cancellationToken);
            await db.Follows
                .Where(f => f.WorkspaceId == view.WorkspaceId && f.TargetKind == FollowKind.View && f.TargetId == view.Id.ToString())
                .ExecuteDeleteAsync(cancellationToken);
            await db.AlertFeeds.Where(f => f.WorkspaceId == view.WorkspaceId && f.ViewId == view.Id).ExecuteDeleteAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });

    public async Task<IReadOnlyDictionary<string, FollowSuggestion>> TargetsAsync(string kind, IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
            return new Dictionary<string, FollowSuggestion>();
        var stored = kind switch
        {
            FollowKind.Subject => db.Subjects.Where(s => ids.Contains(s.Id))
                .Join(db.Subjects, s => s.SameAsId ?? s.Id, meant => meant.Id, (s, meant) => new { s.Id, TargetId = meant.Id, meant.Label }),
            FollowKind.Company => db.Issuers.Where(i => ids.Contains(i.Symbol)).Select(i => new { Id = i.Symbol, TargetId = i.Symbol, Label = i.Name }),
            FollowKind.Development => db.Developments.Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, TargetId = d.Id, Label = d.Title }),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only stored things are looked up here.")
        };
        return await stored.ToDictionaryAsync(s => s.Id, s => new FollowSuggestion(kind, s.TargetId, s.Label), StringComparer.Ordinal, cancellationToken);
    }

    public async Task<ILookup<string, FollowSuggestion>> KnownNamesAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken) =>
        // A drug before a condition of the same name, as for the names in records.
        (await db.SubjectNames.Where(n => keys.Contains(n.Key)).OrderByDescending(n => n.Kind)
            .Join(db.Subjects, n => n.SubjectId, s => s.Id, (n, s) => new { n.Key, s.Id, s.Label }).ToListAsync(cancellationToken))
        .ToLookup(n => n.Key, n => new FollowSuggestion(FollowKind.Subject, n.Id, n.Label), StringComparer.Ordinal);

    public async Task<IReadOnlyList<Issuer>> IssuersAsync(CancellationToken cancellationToken) =>
        await db.Issuers.AsNoTracking().OrderBy(i => i.Symbol).ToListAsync(cancellationToken);

    public async Task<ILookup<string, FollowSuggestion>> ClosestAsync(IReadOnlyCollection<string> names, int take,
        CancellationToken cancellationToken)
    {
        if (names.Count == 0)
            return Array.Empty<ClosestRow>().ToLookup(r => r.Name, r => r.Suggestion);
        // <% is pg_trgm's "nearly part of" (its index finds the subjects). The best 50 names of each are counted, so a
        // word as common as "cancer" costs no more than a rare one.
        var rows = await db.Database.SqlQuery<ClosestRow>($"""
            SELECT n.name AS "Name", c."Kind", c."TargetId", c."Label"
            FROM unnest({names.ToArray()}::text[]) AS n(name)
            CROSS JOIN LATERAL (
                SELECT m.* FROM (
                    SELECT 'company' AS "Kind", i."Symbol"::text AS "TargetId", i."Symbol" || ' · ' || i."Name" AS "Label",
                        (SELECT count(*) FROM "DevelopmentIssuers" di WHERE di."Symbol" = i."Symbol") AS records
                    FROM "Issuers" i WHERE n.name <% i."Name"
                    UNION ALL
                    SELECT 'subject', s."Id", s."Label",
                        (SELECT count(*) FROM "DevelopmentSubjects" ds WHERE ds."SubjectId" = s."Id")
                    FROM (
                        SELECT DISTINCT coalesce("SameAsId", "Id") AS id FROM (
                            SELECT "Id", "SameAsId" FROM "Subjects" WHERE n.name <% "Label"
                            ORDER BY word_similarity(n.name, "Label") DESC, length("Label"), "Id" LIMIT 50) near) meant
                    JOIN "Subjects" s ON s."Id" = meant.id) m
                ORDER BY m.records DESC, m."Label", m."TargetId" LIMIT {take}) c
            """).ToListAsync(cancellationToken);
        return rows.ToLookup(r => r.Name, r => r.Suggestion, StringComparer.Ordinal);
    }

    private sealed class ClosestRow
    {
        public string Name { get; init; } = "";
        public string Kind { get; init; } = "";
        public string TargetId { get; init; } = "";
        public string Label { get; init; } = "";
        public FollowSuggestion Suggestion => new(Kind, TargetId, Label);
    }

    /// <summary>The unique name index can still refuse a concurrent rename; that is the same answer.</summary>
    private async Task SaveViewAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ViewNameTakenException();
        }
    }

    private Task<T> LockedAsync<T>(int lockClass, int key, Func<Task<T>> work, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockClass}, {key})", cancellationToken);
            var result = await work();
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
}
