using Jagveer.Platform.Runtime.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Biostox.Infrastructure.MarketData;

/// <summary>
/// Caches quotes and daily closes, in the <c>worker</c> and <c>all</c> roles when a market data key is
/// set: quotes every <see cref="MarketDataSync.QuoteInterval"/>, daily closes every <see cref="HistoryInterval"/>,
/// each in its own loop so a slow provider never holds up the other. A pass that fails outright (the database is
/// unreachable) runs again after <see cref="RetryAfterError"/>. Nothing on the request path calls a provider.
/// </summary>
public sealed class MarketDataWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<MarketDataWorker> logger) : BackgroundService
{
    public static readonly TimeSpan HistoryInterval = TimeSpan.FromDays(1);
    public static readonly TimeSpan RetryAfterError = TimeSpan.FromMinutes(1);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(
            LoopAsync("quotes", MarketDataSync.QuoteInterval, (sync, _, ct) => sync.RefreshQuotesAsync(ct), stoppingToken),
            LoopAsync("daily closes", HistoryInterval, (sync, first, ct) => sync.RefreshHistoryAsync(skipFresh: first, ct), stoppingToken));

    /// <summary>Runs <paramref name="pass"/> every <paramref name="interval"/>; it learns whether it is the first since start.</summary>
    private async Task LoopAsync(string name, TimeSpan interval, Func<MarketDataSync, bool, CancellationToken, Task<MarketSyncPass>> pass,
        CancellationToken stoppingToken)
    {
        await Task.Yield();
        var tries = new FailedTries(clock, logger);
        var first = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            var started = clock.GetUtcNow();
            var next = interval;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var result = await pass(scope.ServiceProvider.GetRequiredService<MarketDataSync>(), first, stoppingToken);
                first = false;
                tries.Worked("refresh the " + name);
                if (result.Refreshed > 0 || result.Failed > 0)
                    logger.LogInformation("Market data {Pass}: {Refreshed} refreshed, {Failed} without data from the provider, {Fresh} already fresh",
                        name, result.Refreshed, result.Failed, result.Fresh);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                tries.Failed("refresh the " + name, e);
                next = RetryAfterError;
            }

            var wait = started + next - clock.GetUtcNow();
            try
            {
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
