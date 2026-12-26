using Biostox.Application.Catalogs;
using Biostox.Domain.Catalogs;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Biostox.Infrastructure.Catalogs;

/// <summary>
/// Inserts the bundled entries that aren't stored yet. A stored id is skipped (a hidden entry stays hidden), and so is
/// an entry that is the same tool as an approved suggestion; one that is the same tool as a bio.tools entry replaces
/// it. Seed entries are dated by their file's review date.
/// </summary>
public sealed class CatalogSeedImporter(IntelligenceDbContext db, CatalogSeed seed, ILogger<CatalogSeedImporter> logger) : ICatalogSeedImporter
{
    public async Task<int> ImportAsync(CancellationToken cancellationToken = default)
    {
        var (imported, present, skipped, replaced) = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await CatalogRows.LockAsync(db, cancellationToken);
            var stored = await CatalogRows.IdentitiesAsync(db, _ => true, cancellationToken);
            var ids = stored.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            var live = stored.Where(s => !CatalogOrigins.IsSeed(s.Origin)).ToList();
            int added = 0, sameTool = 0, tookOver = 0;
            foreach (var (item, origin, reviewedOn) in seed.Entries)
            {
                if (ids.Contains(item.Id))
                    continue;
                var catalogs = item.Memberships.Select(m => m.CatalogId).ToList();
                var same = live.Count == 0 ? null
                    : CatalogIdentity.Match(live, item.Website, item.Name, catalogs, s => s.Website, s => s.Name, s => s.Catalogs);
                if (same is { Origin: not CatalogOrigins.BioTools })
                {
                    sameTool++;
                    continue;
                }
                var at = new DateTimeOffset(reviewedOn.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                var sources = CatalogRows.Sources(item.Sources.Select(s => new CatalogSourceView(s.Title, s.Url, s.AccessedOn)));
                var entry = CatalogEntry.Create(item.Id, item.Name, item.Description, item.Website, item.Organization, item.License,
                    sources, origin, at, item.Memberships.Select(m => (m.CatalogId, m.Tags)));
                if (same is not null)
                {
                    // The reviewed entry replaces the registry's: it keeps the registry link and the curators' Hide.
                    await db.CatalogItems.Where(x => x.Id == same.Id).ExecuteDeleteAsync(cancellationToken);
                    foreach (var (key, value) in same.ExternalIds)
                        entry.LinkExternal(key, value);
                    if (same.Hidden)
                        entry.Hide();
                    live.Remove(same);
                    tookOver++;
                }
                db.CatalogItems.Add(entry);
                added++;
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (added, ids.Count, sameTool, tookOver);
        });

        if (imported > 0 || skipped > 0)
            logger.LogInformation(
                "Imported the bundled catalogs {Revision}: {Imported} entries ({Present} were already stored, {Skipped} skipped as approved suggestions, {Replaced} replacing bio.tools entries)",
                seed.Revision, imported, present, skipped, replaced);
        else
            logger.LogDebug("The bundled catalogs {Revision} are already imported", seed.Revision);
        return imported;
    }
}
