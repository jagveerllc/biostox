using Biostox.Application.Follows;
using Biostox.Domain.Follows;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Biostox.Infrastructure.Follows;

/// <summary>
/// <see cref="IAlertStore"/> on the Intelligence context. Adding a feed counts against the limit under a
/// transaction-scoped advisory lock per person and workspace (and holds a view feed's view, like a view follow).
/// </summary>
public sealed class AlertStore(IntelligenceDbContext db) : IAlertStore
{
    // pg_advisory_xact_lock(int, int): FollowStore uses 0x4258_0010 and 0x4258_0011.
    private const int FeedLockClass = 0x4258_0012;

    public async Task<IReadOnlyList<AlertFeed>> FeedsAsync(Guid workspaceId, Guid userId, CancellationToken cancellationToken) =>
        await db.AlertFeeds.AsNoTracking()
            .Where(f => f.WorkspaceId == workspaceId && f.UserId == userId)
            .OrderByDescending(f => f.CreatedAt).ThenBy(f => f.Id)
            .ToListAsync(cancellationToken);

    public Task AddFeedAsync(AlertFeed feed, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // Guid hashes are the same in every process, so replicas share the lock.
            var key = feed.WorkspaceId.GetHashCode() ^ feed.UserId.GetHashCode();
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({FeedLockClass}, {key})", cancellationToken);
            if (feed.ViewId is { } viewId && await FollowStore.HoldViewAsync(db, feed.WorkspaceId, viewId, cancellationToken) is null)
                throw new FeedTargetException();
            if (await db.AlertFeeds.CountAsync(f => f.WorkspaceId == feed.WorkspaceId && f.UserId == feed.UserId, cancellationToken)
                >= AlertFeed.MaxPerPerson)
                throw FeedLimitException.Create();
            db.AlertFeeds.Add(feed);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            db.Entry(feed).State = EntityState.Detached;
        });

    public async Task<bool> RemoveFeedAsync(Guid workspaceId, Guid userId, Guid id, CancellationToken cancellationToken) =>
        await db.AlertFeeds.Where(f => f.Id == id && f.WorkspaceId == workspaceId && f.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken) > 0;

    public Task<AlertFeed?> FeedByHashAsync(string tokenHash, CancellationToken cancellationToken) =>
        db.AlertFeeds.AsNoTracking().SingleOrDefaultAsync(f => f.TokenHash == tokenHash, cancellationToken);

    public async Task MarkFeedReadAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        var stale = at - AlertFeed.LastReadResolution;
        await db.AlertFeeds.Where(f => f.Id == id && (f.LastReadAt == null || f.LastReadAt <= stale))
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.LastReadAt, at), cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, string>> SourceUrlsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
            return new Dictionary<string, string>();
        return await db.Developments.AsNoTracking().Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.Url })
            .ToDictionaryAsync(d => d.Id, d => d.Url, StringComparer.Ordinal, cancellationToken);
    }
}
