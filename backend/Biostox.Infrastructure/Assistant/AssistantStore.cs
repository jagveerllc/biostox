using Biostox.Application.Assistant;
using Biostox.Domain.Assistant;
using Biostox.Infrastructure.Intelligence;
using Jagveer.Platform.Contracts;
using Jagveer.Platform.Runtime.Database;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Assistant;

public sealed class AssistantStore(IntelligenceDbContext db) : IAssistantStore
{
    private static readonly ListOrder<AssistantThread> AskedLast = ListOrder<AssistantThread>.ByDescending(t => t.UpdatedAt).ThenBy(t => t.Id);

    private DbSet<AssistantRun> Runs => db.Set<AssistantRun>();
    private DbSet<AssistantThread> Threads => db.Set<AssistantThread>();

    public Task<AssistantRun?> GetRunAsync(Guid id, CancellationToken cancellationToken) =>
        Runs.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<AssistantRun?> ReadRunAsync(Guid id, CancellationToken cancellationToken) =>
        Runs.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public Task<AssistantThread?> GetThreadAsync(Guid workspaceId, Guid userId, Guid threadId, CancellationToken cancellationToken) =>
        Threads.FirstOrDefaultAsync(t => t.Id == threadId && t.WorkspaceId == workspaceId && t.UserId == userId, cancellationToken);

    public Task<ListPage<AssistantThread>> ListThreadsAsync(Guid workspaceId, Guid userId, string? cursor, int? limit, CancellationToken cancellationToken) =>
        AskedLast.PageAsync(Threads.AsNoTracking().Where(t => t.WorkspaceId == workspaceId && t.UserId == userId), cursor, limit, cancellationToken);

    public async Task<IReadOnlyList<AssistantRun>> ListRunsAsync(Guid threadId, int take, CancellationToken cancellationToken)
    {
        var newest = await Runs.AsNoTracking()
            .Where(r => r.ThreadId == threadId)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        newest.Reverse();
        return newest;
    }

    public async Task<IReadOnlyList<AssistantRun>> EarlierAnsweredAsync(Guid threadId, DateTimeOffset before, int take, CancellationToken cancellationToken)
    {
        var newest = await Runs.AsNoTracking()
            .Where(r => r.ThreadId == threadId && r.CreatedAt < before && r.Status == AssistantRunStatus.Succeeded)
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        newest.Reverse();
        return newest;
    }

    public void Add(AssistantThread thread) => Threads.Add(thread);

    public void Add(AssistantRun run) => Runs.Add(run);

    public Task<int> CountStartedSinceAsync(Guid userId, DateTimeOffset since, CancellationToken cancellationToken) =>
        Runs.CountAsync(r => r.UserId == userId && r.CreatedAt >= since, cancellationToken);

    public Task<bool> HasRunningAsync(Guid userId, DateTimeOffset since, CancellationToken cancellationToken) =>
        Runs.AnyAsync(r => r.UserId == userId && r.CreatedAt >= since && r.Status == AssistantRunStatus.Running, cancellationToken);

    public async Task<int> ModelCallsSinceAsync(Guid workspaceId, DateTimeOffset since, CancellationToken cancellationToken) =>
        await Runs.Where(r => r.WorkspaceId == workspaceId && r.CreatedAt >= since).SumAsync(r => (int?)r.ModelCalls, cancellationToken) ?? 0;

    public Task<int> CountFailedSinceAsync(Guid workspaceId, DateTimeOffset since, CancellationToken cancellationToken) =>
        Runs.CountAsync(r => r.WorkspaceId == workspaceId && r.CreatedAt >= since && r.Status == AssistantRunStatus.Failed && r.ModelCalls > 0,
            cancellationToken);

    public Task<int> FailStaleAsync(DateTimeOffset startedBefore, string message, DateTimeOffset now, CancellationToken cancellationToken) =>
        Runs.Where(r => r.Status == AssistantRunStatus.Running && r.CreatedAt < startedBefore)
            .ExecuteUpdateAsync(set => set
                .SetProperty(r => r.Status, AssistantRunStatus.Failed)
                .SetProperty(r => r.Error, message)
                .SetProperty(r => r.CompletedAt, now), cancellationToken);

    public async Task<int> PruneAsync(DateTimeOffset before, CancellationToken cancellationToken)
    {
        var runs = await Runs.Where(r => r.CreatedAt < before).ExecuteDeleteAsync(cancellationToken);
        return runs + await Threads.Where(t => t.UpdatedAt < before).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task SaveWithinQuotaAsync(AssistantRun run, bool starting, Func<Task> check, CancellationToken cancellationToken)
    {
        // Check each user's turn limit and the workspace's daily budget in a fixed order across
        // all API pods. Only database reads and writes run under these transaction-scoped locks.
        var calls = run.ModelCalls;
        try
        {
            await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(async ct =>
            {
                if (starting)
                    await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({0x4258_0004}, {run.UserId.GetHashCode()})", ct);
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({0x4258_0005}, {run.WorkspaceId.GetHashCode()})", ct);
                await check();
                if (!starting && run.ModelCalls == calls) run.BeginModelCall();
                await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct);
            }, ct => Runs.AsNoTracking().AnyAsync(r => r.Id == run.Id && (starting || r.ModelCalls > calls), ct), cancellationToken);
            db.ChangeTracker.AcceptAllChanges();
        }
        catch (DbUpdateConcurrencyException ex)
        {
            foreach (var entry in ex.Entries) await entry.ReloadAsync(CancellationToken.None);
            throw new AssistantConflictException();
        }
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            foreach (var entry in ex.Entries)
                await entry.ReloadAsync(CancellationToken.None);
            throw new AssistantConflictException();
        }
    }
}
