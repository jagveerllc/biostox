using Biostox.Application.Ingestion;
using Biostox.Domain.Markets;
using Biostox.Infrastructure.Iex;
using Biostox.Infrastructure.Ingestion;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.MarketData;

/// <summary>
/// Daily prices from files that anyone may pass on: IEX's, a day old, and the SEC's for the months before the first of
/// those. Both have every company in one file, so all listed companies get their prices, linked to a record or not.
/// </summary>
public sealed class FilePrices(IntelligenceDbContext db, IexClient iex, SourceClient sources, IOptions<IngestionOptions> ingestion, TimeProvider clock)
{
    /// <summary>
    /// A price this many times the one before it is a reverse split, not a gain. The files don't adjust for splits, so the
    /// older prices go.
    /// </summary>
    public const int ReverseSplit = 4;

    /// <summary>IEX keeps its files for five trading days: a week and a holiday.</summary>
    private const int IexDays = 8;

    private static readonly SourceLimits SecLimits = SourceClient.Limits with { MaxBytes = 16 * 1024 * 1024 };

    private DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <summary>The weekdays that IEX may have a file for and whose prices aren't stored, the newest first.</summary>
    public async Task<IReadOnlyList<DateOnly>> MissingDaysAsync(CancellationToken cancellationToken)
    {
        var today = Today;
        var stored = await db.MarketBars.Where(b => b.Provider == MarketProviders.Iex && b.Date >= today.AddDays(-IexDays))
            .Select(b => b.Date).Distinct().ToListAsync(cancellationToken);
        return Enumerable.Range(1, IexDays).Select(n => today.AddDays(-n))
            .Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).Except(stored).ToList();
    }

    /// <summary>Stores the last trade of each company on <paramref name="day"/>, and says for how many. None: IEX has no file for it.</summary>
    public async Task<int> AddDayAsync(DateOnly day, CancellationToken cancellationToken)
    {
        if (await iex.LastTradesAsync(day, cancellationToken) is not { } prices)
            return 0;
        var bars = (await SymbolsAsync(cancellationToken)).Where(s => prices.GetValueOrDefault(s) > 0)
            .Select(s => new MarketBar(s, day, prices[s], MarketProviders.Iex)).ToList();
        if (bars.Count == 0)
            throw new InvalidDataException("None of the companies is in the file.");
        await StoreAsync(bars, () => db.MarketBars.Where(b => b.Date == day).ExecuteDeleteAsync(cancellationToken), cancellationToken);
        return bars.Count;
    }

    /// <summary>
    /// Fills the days without a price from the SEC's files, where none of a file's prices are stored yet. Needs
    /// <c>Ingestion:Sources:Sec:UserAgent</c>, which the SEC asks for.
    /// </summary>
    public async Task<int> AddFiledClosesAsync(CancellationToken cancellationToken)
    {
        var sec = ingestion.Value.Sources.Sec;
        if (!sec.Active)
            return 0;
        var from = MarketDataSync.HistoryFrom(Today);
        var symbols = await SymbolsAsync(cancellationToken);
        var added = 0;
        foreach (var (first, last) in FailedDeliveries.Files(from, Today))
        {
            if (await db.MarketBars.AnyAsync(b => b.Provider == MarketProviders.Sec && b.Date >= first && b.Date <= last, cancellationToken))
                continue;
            IReadOnlyList<FiledClose> closes;
            try
            {
                closes = FailedDeliveries.Parse(await sources.GetBytesAsync("sec", "SEC failed deliveries", FailedDeliveries.Url(first),
                    "application/zip", cancellationToken, SecLimits, sec.UserAgent), symbols);
            }
            catch (SourceFetchException e) when (e.Code == "http-404")
            {
                continue; // Not out yet.
            }
            var stored = await db.MarketBars.Where(b => b.Date >= first.AddDays(-7) && b.Date <= last)
                .Select(b => new { b.Symbol, b.Date }).ToListAsync(cancellationToken);
            var taken = stored.Select(b => (b.Symbol, b.Date)).ToHashSet();
            var bars = closes.Where(c => c.Date >= from && !taken.Contains((c.Symbol, c.Date)))
                .Select(c => new MarketBar(c.Symbol, c.Date, c.Close, MarketProviders.Sec)).ToList();
            await StoreAsync(bars, () => Task.CompletedTask, cancellationToken);
            added += bars.Count;
        }
        return added;
    }

    private async Task<IReadOnlySet<string>> SymbolsAsync(CancellationToken cancellationToken) =>
        (await db.Issuers.Select(i => i.Symbol).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);

    /// <summary>Adds <paramref name="bars"/> and drops what is older than the charts or from before a reverse split.</summary>
    private Task StoreAsync(IReadOnlyList<MarketBar> bars, Func<Task> before, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await before();
            db.MarketBars.AddRange(bars);
            await db.SaveChangesAsync(cancellationToken);
            var from = MarketDataSync.HistoryFrom(Today);
            await db.MarketBars.Where(b => b.Date < from).ExecuteDeleteAsync(cancellationToken);
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM "MarketBars" old USING (
                    SELECT "Symbol", MAX("Date") AS "Date"
                    FROM (SELECT *, LAG("Close") OVER (PARTITION BY "Symbol" ORDER BY "Date") AS "Before" FROM "MarketBars") b
                    WHERE "Close" >= {ReverseSplit} * "Before"
                    GROUP BY "Symbol") split
                WHERE old."Symbol" = split."Symbol" AND old."Date" < split."Date"
                """, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
}
