using Biostox.Application.Ingestion;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// The issuers with a CIK, read on every call: the list changes where migrations run (the bundled directory) and
/// with an operator's <c>Markets:Issuers</c>. Symbols that share a CIK are one filer, named after the first symbol.
/// </summary>
public sealed class IssuerFilers(IServiceScopeFactory scopes) : IFilerDirectory
{
    public async Task<IReadOnlyList<Filer>> ListAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
        var rows = await db.Issuers.AsNoTracking().Where(i => i.Cik != null).Select(i => new { Cik = i.Cik!, i.Symbol, i.Name })
            .ToListAsync(cancellationToken);
        return rows.Where(r => r.Cik.Length == 10 && r.Cik.All(char.IsAsciiDigit))
            .GroupBy(r => r.Cik, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new Filer(g.Key, g.OrderBy(r => r.Symbol, StringComparer.Ordinal).First().Name))
            .ToList();
    }
}
