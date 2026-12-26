using Biostox.Application.Ingestion;
using Biostox.Application.Markets;
using Jagveer.Platform.Runtime.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Biostox.Infrastructure.MarketData;

/// <summary>
/// Reads the files of <see cref="FilePrices"/>, in the <c>worker</c> and <c>all</c> roles when <c>Iex:Enabled</c> is set and
/// Polygon has no key. It looks for the SEC's once a day and for IEX's every <see cref="Interval"/>. A file of IEX's has
/// gigabytes, so one that fails is tried <see cref="MaxTries"/> times and then left out.
/// </summary>
public sealed class FilePricesWorker(IServiceScopeFactory scopes, MarketDataSettings settings, TimeProvider clock, ILogger<FilePricesWorker> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    public const int MaxTries = 3;

    private readonly Dictionary<DateOnly, int> _failures = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.FromFiles)
            return;
        await Task.Yield();
        var tries = new FailedTries(clock, logger);
        var filed = DateTimeOffset.MinValue;
        try
        {
            while (true)
            {
                var now = clock.GetUtcNow();
                try
                {
                    if (now - filed >= TimeSpan.FromDays(1))
                    {
                        await AddFiledAsync(stoppingToken);
                        filed = now;
                    }
                    await AddDaysAsync(stoppingToken);
                    tries.Worked("read the price files");
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    tries.Failed("read the price files", e);
                }
                await Task.Delay(Interval, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task AddFiledAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        try
        {
            var added = await scope.ServiceProvider.GetRequiredService<FilePrices>().AddFiledClosesAsync(cancellationToken);
            if (added > 0)
                logger.LogInformation("Added {Prices} older closing prices from the SEC's files", added);
        }
        catch (Exception e) when (e is SourceFetchException or InvalidDataException)
        {
            logger.LogWarning(e, "The SEC's closing prices could not be read; trying again tomorrow");
        }
    }

    internal async Task AddDaysAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var prices = scope.ServiceProvider.GetRequiredService<FilePrices>();
        foreach (var day in await prices.MissingDaysAsync(cancellationToken))
        {
            if (_failures.GetValueOrDefault(day) >= MaxTries)
                continue;
            var started = clock.GetTimestamp();
            try
            {
                var companies = await prices.AddDayAsync(day, cancellationToken);
                if (companies > 0)
                    logger.LogInformation("Added IEX's prices of {Day} for {Companies} companies in {Minutes:0} minutes",
                        day, companies, clock.GetElapsedTime(started).TotalMinutes);
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                _failures[day] = _failures.GetValueOrDefault(day) + 1;
                logger.LogWarning(e, "IEX's prices of {Day} could not be read ({Tries} of {MaxTries} tries)", day, _failures[day], MaxTries);
            }
        }
        foreach (var old in _failures.Keys.Where(d => d < DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-14)).ToList())
            _failures.Remove(old);
    }
}
