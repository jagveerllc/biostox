using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Markets;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.MarketData;

public sealed class MarketReader(IntelligenceDbContext db) : IMarketReader
{
    public async Task<IReadOnlyList<MarketCompanyView>> CompaniesAsync(bool withQuotes, CancellationToken cancellationToken)
    {
        var counts = await DevelopmentCountsAsync(null, cancellationToken);
        var quotes = withQuotes
            ? await db.MarketQuotes.AsNoTracking().ToDictionaryAsync(q => q.Symbol, cancellationToken)
            : [];
        // Only issuers linked to a development: the directory's other listed companies have nothing to show.
        var issuers = await db.Issuers.AsNoTracking().Where(i => db.DevelopmentIssuers.Any(d => d.Symbol == i.Symbol))
            .OrderBy(i => i.Symbol).ToListAsync(cancellationToken);
        return issuers.Select(i => new MarketCompanyView(i.Symbol, i.Exchange, i.Name, counts.GetValueOrDefault(i.Symbol),
            quotes.TryGetValue(i.Symbol, out var quote) ? View(quote) : null)).ToList();
    }

    public async Task<MarketIssuerView?> IssuerAsync(string symbol, CancellationToken cancellationToken)
    {
        var issuer = await db.Issuers.AsNoTracking().SingleOrDefaultAsync(i => i.Symbol == symbol, cancellationToken);
        if (issuer is null)
            return null;
        var counts = await DevelopmentCountsAsync(symbol, cancellationToken);
        return new MarketIssuerView(issuer.Symbol, issuer.Exchange, issuer.Name, issuer.IdentitySourceUrl, counts.GetValueOrDefault(symbol),
            MarketCurrency.Of(issuer.Exchange));
    }

    public async Task<MarketQuoteView?> QuoteAsync(string symbol, CancellationToken cancellationToken)
    {
        var quote = await db.MarketQuotes.AsNoTracking().SingleOrDefaultAsync(q => q.Symbol == symbol, cancellationToken);
        return quote is null ? null : View(quote);
    }

    public async Task<MarketHistory> HistoryAsync(string symbol, int months, CancellationToken cancellationToken)
    {
        var latest = await db.MarketBars.Where(b => b.Symbol == symbol).MaxAsync(b => (DateOnly?)b.Date, cancellationToken);
        if (latest is null)
            return new MarketHistory(null, []);
        var from = latest.Value.AddMonths(-months);
        var bars = await db.MarketBars.AsNoTracking().Where(b => b.Symbol == symbol && b.Date >= from).OrderBy(b => b.Date)
            .ToListAsync(cancellationToken);
        var providers = bars.AsEnumerable().Reverse().Select(b => b.Provider).Distinct();
        return new MarketHistory(string.Join(" and ", providers), bars.Select(b => new MarketBarView(b.Date, b.Close)).ToList());
    }

    public async Task<CompanyRecords> CompanyRecordsAsync(string symbol, int maxStudies, int maxChanges, CancellationToken cancellationToken)
    {
        var linked = db.DevelopmentIssuers.Where(i => i.Symbol == symbol).Select(i => i.DevelopmentId);
        var kinds = await db.Developments.AsNoTracking().Where(d => linked.Contains(d.Id))
            .GroupBy(d => d.Kind).Select(g => new { g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var studies = await db.Developments.AsNoTracking()
            .Where(d => linked.Contains(d.Id) && d.Kind == DevelopmentKind.ClinicalStudy)
            .OrderByDescending(d => d.EventDate).ThenBy(d => d.Id)
            .Take(maxStudies)
            .Select(d => new FactRecord(d.Id, d.Title, d.EventDate, d.Facts))
            .ToListAsync(cancellationToken);

        var changes = await (
                from c in db.DevelopmentChanges.AsNoTracking()
                join d in db.Developments.AsNoTracking() on c.DevelopmentId equals d.Id
                where linked.Contains(c.DevelopmentId)
                orderby c.DetectedAt descending, c.Id descending
                select new CompanyChangeView(d.Id, d.Title, c.Field, c.Before, c.After, c.DetectedAt))
            .Take(maxChanges)
            .ToListAsync(cancellationToken);

        return new CompanyRecords(
            kinds.ToDictionary(k => k.Key.ToString(), k => k.Count, StringComparer.Ordinal),
            studies,
            changes);
    }

    private Task<Dictionary<string, int>> DevelopmentCountsAsync(string? symbol, CancellationToken cancellationToken) =>
        db.DevelopmentIssuers.AsNoTracking().Where(i => symbol == null || i.Symbol == symbol)
            .GroupBy(i => i.Symbol).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

    private static MarketQuoteView View(MarketQuote q) => new(q.Price, q.Change, q.ChangePercent, q.Currency, q.AsOf, q.Provider);
}
