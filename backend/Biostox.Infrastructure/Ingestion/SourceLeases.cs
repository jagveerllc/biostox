using Biostox.Application.Common;
using Biostox.Domain;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>A source's lease was taken over (it expired while the run was slow); the run stops without writing.</summary>
public sealed class LeaseLostException(string key) : Exception($"The lease on {key} was lost.");

/// <summary>
/// The one lease mechanism: a <c>SourceStates</c> row per source, leased with the database clock
/// (<c>now()</c>), so workers on different machines agree. Every write after the lease is taken checks the owner.
/// </summary>
public sealed class SourceLeases(IntelligenceDbContext db)
{
    /// <summary>Adds a row, due now, for every source that has none.</summary>
    public async Task EnsureAsync(IEnumerable<string> keys, CancellationToken cancellationToken)
    {
        foreach (var key in keys)
            await db.Database.ExecuteSqlAsync(
                $"""INSERT INTO "SourceStates" ("Key", "NextRunAt", "ItemCount") VALUES ({key}, now(), 0) ON CONFLICT ("Key") DO NOTHING""",
                cancellationToken);
    }

    /// <summary>Takes the lease when the source is due and nobody holds it, and returns its state; otherwise null.</summary>
    public async Task<SourceState?> TryTakeAsync(string key, string owner, TimeSpan lease, CancellationToken cancellationToken)
    {
        var taken = await db.Database.ExecuteSqlAsync(
            $"""
             UPDATE "SourceStates" SET "LeaseOwner" = {owner}, "LeaseExpiresAt" = now() + {lease}
             WHERE "Key" = {key} AND "NextRunAt" <= now() AND ("LeaseExpiresAt" IS NULL OR "LeaseExpiresAt" < now())
             """, cancellationToken);
        return taken == 1 ? await db.SourceStates.AsNoTracking().SingleAsync(s => s.Key == key, cancellationToken) : null;
    }

    /// <summary>Stores the cursor and extends the lease, in the caller's transaction (with the page it belongs to).</summary>
    public async Task AdvanceAsync(string key, string owner, string? cursor, TimeSpan lease, CancellationToken cancellationToken)
    {
        var updated = await db.Database.ExecuteSqlAsync(
            $"""
             UPDATE "SourceStates" SET "Cursor" = {cursor}, "LeaseExpiresAt" = now() + {lease}
             WHERE "Key" = {key} AND "LeaseOwner" = {owner}
             """, cancellationToken);
        if (updated != 1)
            throw new LeaseLostException(key);
    }

    /// <summary>
    /// Records a successful run. The first one that <paramref name="caughtUp"/> stamps <c>BackfilledAt</c> with the
    /// newest first-seen or created time stored so far (records, PubMed's articles, Catalogs entries): those come from
    /// the writers' clock (the first-seen stamp only grows), so what the backfill wrote is never counted as new and what
    /// a later run writes always is.
    /// </summary>
    public Task SucceedAsync(string key, string owner, int itemCount, TimeSpan nextRunIn, bool caughtUp, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""
             UPDATE "SourceStates" SET "LeaseOwner" = NULL, "LeaseExpiresAt" = NULL, "LastAttemptAt" = now(), "LastSuccessAt" = now(),
               "LastError" = NULL, "ItemCount" = {itemCount}, "NextRunAt" = now() + {nextRunIn},
               "BackfilledAt" = COALESCE("BackfilledAt", CASE WHEN {caughtUp} THEN COALESCE(GREATEST(
                 (SELECT max("FirstSeenAt") FROM "Developments"), (SELECT max("FirstSeenAt") FROM "StudyPublications"),
                 (SELECT max("CreatedAt") FROM "CatalogItems")), now()) END)
             WHERE "Key" = {key} AND "LeaseOwner" = {owner}
             """, cancellationToken);

    public Task FailAsync(string key, string owner, string error, TimeSpan retryIn, CancellationToken cancellationToken)
    {
        var message = UntrustedText.Clean(StoredText.Cut(error, SourceState.MaxErrorLength));
        return db.Database.ExecuteSqlAsync(
            $"""
             UPDATE "SourceStates" SET "LeaseOwner" = NULL, "LeaseExpiresAt" = NULL, "LastAttemptAt" = now(), "LastError" = {message},
               "NextRunAt" = now() + {retryIn}
             WHERE "Key" = {key} AND "LeaseOwner" = {owner}
             """, cancellationToken);
    }

    /// <summary>Gives the lease back without recording a run (the worker is stopping).</summary>
    public Task ReleaseAsync(string key, string owner, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""UPDATE "SourceStates" SET "LeaseOwner" = NULL, "LeaseExpiresAt" = NULL WHERE "Key" = {key} AND "LeaseOwner" = {owner}""",
            cancellationToken);
}
