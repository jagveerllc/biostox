using Biostox.Application.Common;
using Biostox.Application.Explore;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.MarketData;

/// <summary>
/// Writes <c>Markets:Issuers</c> into <c>Issuers</c>: a new symbol is added, a stored one takes the configured
/// identity. Then stored developments whose organization in an issuer relation is one of a configured issuer's aliases
/// are linked to it (<see cref="IssuerLinks"/>, basis <c>alias</c>, as ingestion links new records), so an added
/// issuer shows its existing developments. Runs under the store's write lock, in one transaction; a configured issuer that is later removed
/// from the settings stays stored.
/// </summary>
public sealed class ConfiguredIssuers(IntelligenceDbContext db, IOptions<MarketsOptions> options, ILogger<ConfiguredIssuers> logger)
    : IConfiguredIssuers
{
    public async Task<ConfiguredIssuersResult> ApplyAsync(CancellationToken cancellationToken = default)
    {
        var configured = options.Value.Issuers;
        if (configured.Count == 0)
            return new ConfiguredIssuersResult(0, 0, 0);

        var result = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await DevelopmentRows.LockAsync(db, cancellationToken);

            var symbols = configured.Select(i => i.Symbol).ToList();
            var stored = await db.Issuers.Where(i => symbols.Contains(i.Symbol)).ToDictionaryAsync(i => i.Symbol, cancellationToken);
            int added = 0, updated = 0;
            foreach (var issuer in configured)
            {
                var aliases = issuer.Aliases.Select(Text);
                if (stored.TryGetValue(issuer.Symbol, out var existing))
                {
                    existing.Update(Text(issuer.Exchange), Text(issuer.Name), Text(issuer.IdentitySourceUrl), aliases);
                    updated++;
                }
                else
                {
                    db.Issuers.Add(new Issuer(issuer.Symbol, Text(issuer.Exchange), Text(issuer.Name), Text(issuer.IdentitySourceUrl), aliases));
                    added++;
                }
            }
            await db.SaveChangesAsync(cancellationToken);
            var linked = await IssuerLinks.ReconcileAsync(db, symbols, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new ConfiguredIssuersResult(added, updated, linked);
        });

        logger.LogInformation("Markets:Issuers: {Added} issuers added, {Updated} replaced, {Linked} developments newly linked",
            result.Added, result.Updated, result.Linked);
        return result;
    }

    /// <summary>Settings text as stored: control characters PostgreSQL can't hold removed, trimmed.</summary>
    private static string Text(string value) => UntrustedText.Clean(value).Trim();
}
