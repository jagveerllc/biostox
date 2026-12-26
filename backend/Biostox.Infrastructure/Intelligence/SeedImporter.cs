using Biostox.Application.Explore;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Explore.Store;
using Biostox.Application.Markets;
using Biostox.Domain.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Intelligence;

/// <summary>
/// Inserts the bundled developments and issuers that aren't stored yet. A stored id is skipped entirely (its
/// children too), so a record a source has since updated keeps the source's version. A stored bundled issuer gains
/// the directory's aliases it doesn't have and its SEC key, unless <c>Markets:Issuers</c> names it (the operator's
/// identity stands). Then stored records whose organizations name an issuer they aren't linked to yet are linked
/// (<see cref="IssuerLinks"/>): records stored before an issuer, an alias or an issuer relation existed.
/// </summary>
public sealed class SeedImporter(IntelligenceDbContext db, SeedCollection seed, IOptions<MarketsOptions> markets, ILogger<SeedImporter> logger)
    : ISeedImporter
{
    public async Task<SeedImportResult> ImportAsync(CancellationToken cancellationToken = default)
    {
        var developments = SeedRecords.Developments(seed);
        var issuers = SeedRecords.Issuers();
        var result = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await DevelopmentRows.LockAsync(db, cancellationToken);

            var symbols = issuers.Select(i => i.Symbol).ToList();
            var storedIssuers = await db.Issuers.Where(i => symbols.Contains(i.Symbol)).ToDictionaryAsync(i => i.Symbol, cancellationToken);
            var newIssuers = issuers.Where(i => !storedIssuers.ContainsKey(i.Symbol))
                .Select(i => new Issuer(i.Symbol, i.Exchange, i.Name, i.IdentitySourceUrl, i.Aliases, i.Cik)).ToList();
            db.Issuers.AddRange(newIssuers);
            // Issuers stored by an earlier release gain the directory's new aliases and their SEC key; an operator's
            // Markets:Issuers entry replaces the identity after this, so it is left alone.
            var configured = markets.Value.Issuers.Select(i => i.Symbol).ToHashSet(StringComparer.Ordinal);
            var aliasesAdded = 0;
            foreach (var bundled in issuers)
            {
                if (!storedIssuers.TryGetValue(bundled.Symbol, out var storedIssuer) || configured.Contains(bundled.Symbol))
                    continue;
                if (storedIssuer.Cik is null && Issuer.IsCik(bundled.Cik))
                    storedIssuer.SetCik(bundled.Cik);
                aliasesAdded += storedIssuer.AddAliases(bundled.Aliases);
            }
            var issuerNames = await db.Issuers.AsNoTracking().ToDictionaryAsync(i => i.Symbol, i => i.Name, cancellationToken);
            foreach (var issuer in newIssuers)
                issuerNames[issuer.Symbol] = issuer.Name;

            var ids = developments.Select(d => d.Draft.Id).ToList();
            var stored = (await db.Developments.Where(d => ids.Contains(d.Id)).Select(d => d.Id).ToListAsync(cancellationToken)).ToHashSet();
            var missing = developments.Where(d => !stored.Contains(d.Draft.Id)).ToList();
            var rows = missing.Select(Row).ToList();
            var meanings = await DevelopmentRows.EnsureSubjectsAsync(db, rows.Select(r => r.Draft), cancellationToken);
            foreach (var (record, draft) in rows)
            {
                var development = Development.Create(DevelopmentRows.Content(draft, draft.ContentHash()), record.FirstSeenAt);
                DevelopmentRows.ApplySources(development, draft, meanings);
                development.ReplaceStructures(AssociationBasis.Rule,
                    DevelopmentRows.Structures(AssociationBasis.Rule, DevelopmentRows.Associations(record.RuleAssociations)), ExploreTaxonomy.LensOf);
                development.ReplaceStructures(AssociationBasis.Curated,
                    DevelopmentRows.Structures(AssociationBasis.Curated, DevelopmentRows.Associations(record.CuratedAssociations)), ExploreTaxonomy.LensOf);
                development.ReplaceIssuers(IssuerBasis.Curated, record.Issuers.Select(i =>
                    new DevelopmentIssuer(i.Symbol, i.Role, i.SourceUrl, i.Locator, IssuerBasis.Curated)));
                development.Classify(record.Domains, SeedRecords.RuleRevision, StudyFilters.Of(draft.Facts));
                DevelopmentRows.Index(development, draft.Subjects.Select(s => s.Label), issuerNames);
                db.Developments.Add(development);
            }
            await db.SaveChangesAsync(cancellationToken);
            await DevelopmentRows.RefreshCellsAsync(db, db.ChangeTracker.Entries<Development>().SelectMany(e => e.Entity.CellKeys), cancellationToken);
            var linked = await IssuerLinks.ReconcileAsync(db, null, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SeedImportResult(missing.Count, stored.Count, newIssuers.Count) { AliasesAdded = aliasesAdded, Linked = linked };
        });

        if (result.Imported > 0 || result.Issuers > 0 || result.AliasesAdded > 0 || result.Linked > 0)
            logger.LogInformation(
                "Imported the bundled collection {Revision}: {Imported} developments and {Issuers} issuers ({Present} developments were already " +
                "stored), {AliasesAdded} aliases added to stored issuers; {Linked} stored developments newly linked to a company",
                seed.Dataset.Revision, result.Imported, result.Issuers, result.AlreadyPresent, result.AliasesAdded, result.Linked);
        else
            logger.LogDebug("The bundled collection {Revision} is already imported", seed.Dataset.Revision);
        return result;
    }

    private static (SeedDevelopment Record, DevelopmentDraft Draft) Row(SeedDevelopment record)
    {
        var normalized = DevelopmentRows.Normalize(new ClassifiedDraft(record.Draft, DevelopmentClassification.None))
            ?? throw new InvalidOperationException($"The bundled record {record.Draft.Id} doesn't fit the development store.");
        return (record, normalized.Draft);
    }
}
