using System.Collections.Concurrent;
using System.Threading.Channels;
using Jagveer.Platform.Runtime.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Biostox.Application.Assistant;

/// <summary>What the queue runs: a stored turn, and whose it is.</summary>
public sealed record AssistantStart(Guid RunId, Guid UserId);

/// <summary>
/// The assistant's hosted queue in the API process. <see cref="AssistantOptions.MaxConcurrentRuns"/> turns run at
/// once, each in its own scope; a few more wait, and past that a new turn is refused (429). One person has at most one
/// turn queued or running here.
/// <para>
/// It also cleans up: at startup and every minute after, turns still Running past <see cref="AssistantOptions.StaleAfter"/>
/// (no turn runs that long, so a stopped process left them) are marked Failed; once a day, turns asked more than 30
/// days ago are deleted, and threads last asked in more than 30 days ago. The age rule, rather than "every Running row at startup", leaves
/// another API replica's live turns alone.
/// </para>
/// </summary>
public sealed class AssistantQueue(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<AssistantQueue> logger) : BackgroundService
{
    public const string StaleMessage = "The assistant stopped before it finished (the server restarted). Try again.";

    /// <summary>How often stale turns are looked for.</summary>
    public static TimeSpan CleanUpInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How long a reservation waits for the person's last turn to give back its place (it saves first).</summary>
    public static TimeSpan ReserveWait { get; set; } = TimeSpan.FromSeconds(2);

    private readonly Channel<AssistantStart> _queue = Channel.CreateUnbounded<AssistantStart>(new UnboundedChannelOptions { SingleWriter = false });
    private readonly Lock _gate = new();
    private readonly HashSet<Guid> _users = [];
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _running = new();
    private readonly FailedTries _tries = new(clock, logger);
    private DateTimeOffset? _lastPruned;

    public enum Reservation
    {
        Held,
        UserBusy,
        Full
    }

    /// <summary>Turns queued or running at once in this process: four times the turns that run at once.</summary>
    public int Capacity => AssistantOptions.MaxConcurrentRuns * 4;

    public bool IsBusy(Guid userId)
    {
        lock (_gate)
            return _users.Contains(userId);
    }

    /// <summary>Holds a place for one turn of <paramref name="userId"/>; false when they have one or the queue is full.</summary>
    public bool TryReserve(Guid userId)
    {
        lock (_gate)
        {
            if (_users.Contains(userId) || _users.Count >= Capacity)
                return false;
            _users.Add(userId);
            return true;
        }
    }

    /// <summary>
    /// <see cref="TryReserve"/>, waiting a moment while the person's place is still held: a turn is saved as finished just
    /// before its place is given back, so a question right after an answer would otherwise be refused.
    /// </summary>
    public async Task<Reservation> ReserveAsync(Guid userId, CancellationToken cancellationToken)
    {
        var deadline = clock.GetUtcNow() + ReserveWait;
        while (true)
        {
            if (TryReserve(userId))
                return Reservation.Held;
            if (!IsBusy(userId))
                return Reservation.Full;
            if (clock.GetUtcNow() >= deadline)
                return Reservation.UserBusy;
            await Task.Delay(TimeSpan.FromMilliseconds(50), clock, cancellationToken);
        }
    }

    public void Unreserve(Guid userId)
    {
        lock (_gate)
            _users.Remove(userId);
    }

    /// <summary>Queues a turn whose place is held.</summary>
    public void Enqueue(AssistantStart start)
    {
        if (!_queue.Writer.TryWrite(start))
            Unreserve(start.UserId);
    }

    /// <summary>Stops a turn running in this process now (it ends Cancelled).</summary>
    public void Cancel(Guid runId)
    {
        if (!_running.TryGetValue(runId, out var cancel))
            return;
        try
        {
            cancel.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // It just finished.
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var workers = Enumerable.Range(0, AssistantOptions.MaxConcurrentRuns).Select(_ => WorkAsync(stoppingToken)).ToList();
        workers.Add(CleanUpLoopAsync(stoppingToken));
        await Task.WhenAll(workers);
    }

    private async Task WorkAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var start in _queue.Reader.ReadAllAsync(stoppingToken))
                await RunAsync(start, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task RunAsync(AssistantStart start, CancellationToken stoppingToken)
    {
        using var cancel = new CancellationTokenSource();
        _running[start.RunId] = cancel;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AssistantRunner>().RunAsync(start, cancel.Token, stoppingToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Assistant turn {RunId} failed outside its runner", start.RunId);
        }
        finally
        {
            _running.TryRemove(start.RunId, out _);
            Unreserve(start.UserId);
        }
    }

    private async Task CleanUpLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await CleanUpAsync(stoppingToken);
            try
            {
                await Task.Delay(CleanUpInterval, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Deletes turns asked more than 30 days ago, and threads last asked in more than 30 days ago.</summary>
    public async Task PruneAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        await PruneAsync(scope.ServiceProvider.GetRequiredService<IAssistantStore>(), clock.GetUtcNow(), cancellationToken);
    }

    private async Task PruneAsync(IAssistantStore store, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var pruned = await store.PruneAsync(now - AssistantOptions.Retention, cancellationToken);
        if (pruned > 0)
            logger.LogInformation("Pruned {Count} assistant turns and threads older than 30 days", pruned);
    }

    /// <summary>Marks stale Running turns Failed, and prunes old threads once a day.</summary>
    public async Task CleanUpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IAssistantStore>();
            var now = clock.GetUtcNow();
            var failed = await store.FailStaleAsync(now - AssistantOptions.StaleAfter, StaleMessage, now, cancellationToken);
            if (failed > 0)
                logger.LogWarning("Marked {Count} assistant turns left running by a stopped process as failed", failed);
            if (_lastPruned is not { } last || now - last >= TimeSpan.FromDays(1))
            {
                await PruneAsync(store, now, cancellationToken);
                _lastPruned = now;
            }
            _tries.Worked("clean up the questions to Ask");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _tries.Failed("clean up the questions to Ask", ex);
        }
    }
}
