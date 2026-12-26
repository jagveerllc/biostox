using Biostox.Application.Markets;
using Biostox.Domain.Follows;
using Biostox.Domain.Markets;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.MarketData;

/// <summary>What one pass did: issuers refreshed, issuers whose provider returned nothing, and issuers skipped as fresh.</summary>
public sealed record MarketSyncPass(int Refreshed, int Failed, int Fresh);

/// <summary>
/// The market-data worker's passes. Quotes come from Finnhub; daily closes from Polygon, or from
/// Finnhub when Polygon isn't configured. Requests go one at a time, so each provider's pacer
/// (<c>RequestsPerMinute</c>) only ever delays them. A provider that fails or returns nothing changes nothing: the
/// last good values stay with their dates.
/// </summary>
public sealed class MarketDataSync(IntelligenceDbContext db, IFinnhubClient finnhub, IPolygonClient polygon, TimeProvider clock)
{
    public static readonly TimeSpan QuoteInterval = TimeSpan.FromMinutes(15);

    /// <summary>A quote stored less than this long ago is fresh, so a restarted worker doesn't fetch it again.</summary>
    public static readonly TimeSpan QuoteFreshFor = QuoteInterval - TimeSpan.FromMinutes(1);

    public const int HistoryMonths = 6;

    /// <summary>The first day whose close is kept: six months back for the 6M chart, and a week more so it starts full.</summary>
    public static DateOnly HistoryFrom(DateOnly today) => today.AddMonths(-HistoryMonths).AddDays(-7);

    /// <summary>
    /// Fetches a quote for each issuer in use whose stored quote isn't fresh. While the US market is closed the last
    /// quote after its close stays fresh, so nights and weekends ask for nothing.
    /// </summary>
    public async Task<MarketSyncPass> RefreshQuotesAsync(CancellationToken cancellationToken)
    {
        if (!finnhub.IsConfigured)
            return new MarketSyncPass(0, 0, 0);

        var issuers = await InUse().OrderBy(i => i.Symbol).Select(i => new { i.Symbol, i.Exchange }).ToListAsync(cancellationToken);
        var stored = await db.MarketQuotes.ToDictionaryAsync(q => q.Symbol, cancellationToken);
        int refreshed = 0, failed = 0, fresh = 0;
        foreach (var issuer in issuers)
        {
            var currency = MarketCurrency.Of(issuer.Exchange);
            if (stored.TryGetValue(issuer.Symbol, out var existing) && (existing.RefreshedAt > clock.GetUtcNow() - QuoteFreshFor
                || (currency == "USD" && !UsMarketHours.TradedSince(existing.RefreshedAt, clock.GetUtcNow()))))
            {
                fresh++;
                continue;
            }

            var quote = await finnhub.GetQuoteAsync(issuer.Symbol, cancellationToken);
            if (quote is null || quote.CurrentPrice <= 0)
            {
                failed++;
                continue;
            }

            var now = clock.GetUtcNow();
            var asOf = At(quote.Timestamp, now) ?? now;
            if (existing is null)
                db.MarketQuotes.Add(new MarketQuote(issuer.Symbol, quote.CurrentPrice, quote.Change, quote.ChangePercent, currency, asOf,
                    MarketProviders.Finnhub, now));
            else
                existing.Update(quote.CurrentPrice, quote.Change, quote.ChangePercent, currency, asOf, MarketProviders.Finnhub, now);
            await db.SaveChangesAsync(cancellationToken);
            refreshed++;
        }
        return new MarketSyncPass(refreshed, failed, fresh);
    }

    /// <summary>
    /// Replaces each issuer's daily closes with the provider's last six months (one request per issuer). With
    /// <paramref name="skipFresh"/> (a worker's first pass after it starts) issuers whose closes from this provider
    /// already reach yesterday are skipped, so a restart doesn't fetch them again; the daily passes fetch every issuer.
    /// </summary>
    public async Task<MarketSyncPass> RefreshHistoryAsync(bool skipFresh, CancellationToken cancellationToken)
    {
        var provider = polygon.IsConfigured ? MarketProviders.Polygon : finnhub.IsConfigured ? MarketProviders.Finnhub : null;
        if (provider is null)
            return new MarketSyncPass(0, 0, 0);

        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var from = HistoryFrom(today);
        var symbols = await InUse().OrderBy(i => i.Symbol).Select(i => i.Symbol).ToListAsync(cancellationToken);
        var latest = await db.MarketBars.AsNoTracking().Where(b => b.Provider == provider)
            .GroupBy(b => b.Symbol).Select(g => new { g.Key, Date = g.Max(b => b.Date) })
            .ToDictionaryAsync(x => x.Key, x => x.Date, cancellationToken);
        int refreshed = 0, failed = 0, fresh = 0;
        foreach (var symbol in symbols)
        {
            if (skipFresh && latest.TryGetValue(symbol, out var last) && last >= today.AddDays(-1))
            {
                fresh++;
                continue;
            }

            var fromSeconds = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();
            var candles = provider == MarketProviders.Polygon
                ? await polygon.GetCandlesAsync(symbol, "D", fromSeconds, now.ToUnixTimeSeconds(), cancellationToken)
                : await finnhub.GetCandlesAsync(symbol, "D", fromSeconds, now.ToUnixTimeSeconds(), cancellationToken);
            var bars = Bars(symbol, candles, provider, from, now);
            if (bars.Count == 0)
            {
                failed++;
                continue;
            }

            await ReplaceBarsAsync(symbol, bars, cancellationToken);
            refreshed++;
        }
        return new MarketSyncPass(refreshed, failed, fresh);
    }

    /// <summary>
    /// Deletes the prices of providers that are no longer in use, whose terms may not let an installation keep or show them.
    /// </summary>
    public async Task<int> ForgetUnusedAsync(MarketDataSettings settings, CancellationToken cancellationToken) =>
        await db.MarketQuotes.Where(q => !settings.Quotes.Contains(q.Provider)).ExecuteDeleteAsync(cancellationToken) +
        await db.MarketBars.Where(b => !settings.Closes.Contains(b.Provider)).ExecuteDeleteAsync(cancellationToken);

    /// <summary>
    /// The issuers whose prices someone can see: linked to a stored development, or followed. The bundled directory
    /// lists hundreds of listed companies, most never named by a record; fetching them all would spend the providers'
    /// request budgets for nothing.
    /// </summary>
    private IQueryable<Domain.Intelligence.Issuer> InUse() =>
        db.Issuers.AsNoTracking().Where(i =>
            db.DevelopmentIssuers.Any(d => d.Symbol == i.Symbol) ||
            db.Follows.Any(f => f.TargetKind == FollowKind.Company && f.TargetId == i.Symbol));

    private static List<MarketBar> Bars(string symbol, FinnhubCandleData? candles, string provider, DateOnly from, DateTimeOffset now)
    {
        if (candles is null || candles.Timestamps.Count != candles.Close.Count)
            return [];
        return candles.Timestamps.Zip(candles.Close)
            .Select(p => (At: At(p.First, now), Close: p.Second))
            .Where(p => p.At is not null && p.Close > 0)
            .Select(p => (Date: DateOnly.FromDateTime(p.At!.Value.UtcDateTime), p.Close))
            .Where(p => p.Date >= from)
            .GroupBy(p => p.Date).Select(g => g.Last())
            .Select(p => new MarketBar(symbol, p.Date, p.Close, provider))
            .ToList();
    }

    /// <summary>When a price is from. Null for a time that no price can have: none, or one that is still to come.</summary>
    private static DateTimeOffset? At(long seconds, DateTimeOffset now) =>
        seconds > 0 && seconds <= now.AddDays(1).ToUnixTimeSeconds() ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;

    private Task ReplaceBarsAsync(string symbol, IReadOnlyList<MarketBar> bars, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.MarketBars.Where(b => b.Symbol == symbol).ExecuteDeleteAsync(cancellationToken);
            db.MarketBars.AddRange(bars);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
}
