using Biostox.Application.Follows;
using Jagveer.Platform.Runtime.Channels;
using Jagveer.Platform.Runtime.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Biostox.Infrastructure.Workspaces;

/// <summary>
/// Posts the briefings that are due to the channels that want them. One that can't be written is tried again until the day
/// ends, and the others don't wait for it. Every replica may run it: a day's briefing is saved with its post, once.
/// </summary>
public sealed class BriefingWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<BriefingWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

    private readonly FailedTries _tries = new(clock, logger);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Pause, clock);
        do
        {
            try
            {
                await RunAsync(stoppingToken);
                _tries.Worked("look for briefings that are due");
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _tries.Failed("look for briefings that are due", ex);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (BriefingSchedule.Due(now, BriefingEvents.All) is not { Day: var today })
            return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkspacesDbContext>();
        var waiting = await db.Set<Channel>().AsNoTracking()
            .Where(c => c.Enabled && !db.Briefings.Any(b => b.WorkspaceId == c.OwnerId && b.DoneOn >= today))
            .OrderBy(c => c.OwnerId).ToListAsync(ct);
        foreach (var channel in waiting)
        {
            // Somebody who has just set it up expects the first one at the next hour, not at once.
            if (BriefingSchedule.Due(now, channel.Events) is not { } round || channel.ChangedAt >= round.At)
                continue;
            try
            {
                await PostAsync(channel.OwnerId, round, ct);
                _tries.Worked($"write the briefing of workspace {channel.OwnerId}");
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _tries.Failed($"write the briefing of workspace {channel.OwnerId}", ex);
            }
        }
    }

    internal async Task PostAsync(Guid workspaceId, BriefingRound round, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var writer = services.GetRequiredService<BriefingWriter>();
        var message = await writer.WriteAsync(workspaceId, round, ct);
        // Only now: asking Accounts who is there makes the context forget what it had loaded.
        var store = services.GetRequiredService<IBriefingStore>();
        var briefing = await store.GetAsync(workspaceId, ct);
        // Another replica may have finished while we wrote the message. In that case Done would be
        // unchanged and no concurrency check would run when the post was saved.
        if (briefing.DoneOn >= round.Day)
            return;
        if (message is not null)
            await services.GetRequiredService<IChannels>().PostAsync(workspaceId, message with { Detail = await writer.CommentAsync(briefing, ct) }, ct);
        briefing.Done(round.Day, posted: message is not null);
        // When this saves nothing, another replica posted it or a comment came in. The next look finds out which.
        await store.SaveAsync(ct);
    }
}
