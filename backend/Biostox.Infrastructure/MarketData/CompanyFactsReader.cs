using System.Text.Json;
using Biostox.Application.Markets;
using Biostox.Domain.Markets;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.MarketData;

/// <summary>Store-only, including the linked events used for price overlays when no SEC data is available.</summary>
public sealed class CompanyFactsReader(IntelligenceDbContext db) : ICompanyFactsReader
{
    public async Task<CompanyFactsView?> GetAsync(string symbol, CancellationToken cancellationToken)
    {
        var issuer = await db.Issuers.AsNoTracking().SingleOrDefaultAsync(i => i.Symbol == symbol, cancellationToken);
        if (issuer is null)
            return null;
        var cache = issuer.Cik is null ? null : await db.Set<CompanyFactCache>().AsNoTracking()
            .SingleOrDefaultAsync(c => c.Cik == issuer.Cik, cancellationToken);
        var events = await (
            from i in db.DevelopmentIssuers.AsNoTracking()
            join d in db.Developments.AsNoTracking() on i.DevelopmentId equals d.Id
            where i.Symbol == symbol
            orderby d.EventDate descending, d.Id
            select new CompanyEvent(d.Id, d.EventDate, d.Kind.ToString(), d.Title)
        ).Take(200).ToListAsync(cancellationToken);
        return new CompanyFactsView(symbol, issuer.Cik, cache?.RefreshedAt,
            cache is null ? [] : JsonSerializer.Deserialize<ReportedFact[]>(cache.Facts) ?? [], events, RegulatoryCalendar.For(issuer.Cik));
    }
}
