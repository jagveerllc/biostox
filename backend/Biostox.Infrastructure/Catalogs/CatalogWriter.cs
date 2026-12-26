using Biostox.Application.Catalogs;
using Biostox.Domain.Catalogs;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Catalogs;

/// <summary>
/// <see cref="ICatalogWriter"/> in the caller's transaction, under the catalog write lock: per draft, the entry with
/// its id (updated when the registry changed it, if it is that registry id's entry), else the reviewed entry already linked to its registry id (left
/// alone), else a reviewed entry that is the same tool and not yet linked (linked now), else a new entry.
/// </summary>
public sealed class CatalogWriter(IntelligenceDbContext db) : ICatalogWriter
{
    public async Task<CatalogWriteResult> UpsertAsync(IReadOnlyList<CatalogDraft> drafts, CancellationToken cancellationToken)
    {
        if (drafts.Count == 0)
            return CatalogWriteResult.None;
        await CatalogRows.LockAsync(db, cancellationToken);

        var ids = drafts.Select(d => d.Id).Distinct().ToList();
        var own = await db.CatalogItems.Include(x => x.Memberships).Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, StringComparer.Ordinal, cancellationToken);
        var linked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in drafts.Select(d => d.ExternalKey).Distinct())
        {
            var external = drafts.Where(d => d.ExternalKey == key).Select(d => d.ExternalId).Distinct().ToArray();
            var found = await db.Database.SqlQuery<string>(
                $"""SELECT "ExternalIds" ->> {key} AS "Value" FROM "CatalogItems" WHERE "Origin" <> {CatalogOrigins.BioTools} AND "ExternalIds" ->> {key} = ANY({external})""")
                .ToListAsync(cancellationToken);
            linked.UnionWith(found.Select(id => key + ":" + id));
        }
        var websites = drafts.Select(d => CatalogIdentity.Website(d.Website)).Distinct().ToList();
        var names = drafts.Select(d => CatalogIdentity.Name(d.Name)).Distinct().ToList();
        var reviewed = (await CatalogRows.IdentitiesAsync(db, x => x.Origin != CatalogOrigins.BioTools
            && (websites.Contains(x.NormalizedWebsite) || names.Contains(x.NormalizedName)), cancellationToken)).ToList();

        int inserted = 0, updated = 0, linkedNow = 0, unchanged = 0;
        foreach (var draft in drafts.DistinctBy(d => d.Id))
        {
            var sources = CatalogRows.Sources(draft.Sources);
            if (own.TryGetValue(draft.Id, out var entry))
            {
                // Two registry ids can fold to one entry id (case, '.', '_'): only the entry's own registry id updates it.
                if (entry.Origin == draft.Origin && entry.ExternalId(draft.ExternalKey) == draft.ExternalId
                    && entry.Update(draft.Name, draft.Description, draft.Website, draft.Organization, draft.License, sources, draft.Memberships, draft.UpdatedAt))
                    updated++;
                else
                    unchanged++;
                continue;
            }
            if (linked.Contains(draft.ExternalKey + ":" + draft.ExternalId))
            {
                unchanged++;
                continue;
            }
            var free = reviewed.Where(r => r.ExternalIds.All(e => e.Key != draft.ExternalKey)).ToList();
            var match = CatalogIdentity.Match(free, draft.Website, draft.Name, draft.Memberships.Select(m => m.CatalogId).ToList(),
                r => r.Website, r => r.Name, r => r.Catalogs);
            if (match is not null)
            {
                var target = await db.CatalogItems.SingleAsync(x => x.Id == match.Id, cancellationToken);
                target.LinkExternal(draft.ExternalKey, draft.ExternalId);
                reviewed.Remove(match);
                reviewed.Add(match with { ExternalIds = new Dictionary<string, string>(match.ExternalIds) { [draft.ExternalKey] = draft.ExternalId } });
                linked.Add(draft.ExternalKey + ":" + draft.ExternalId);
                linkedNow++;
                continue;
            }
            var created = CatalogEntry.Create(draft.Id, draft.Name, draft.Description, draft.Website, draft.Organization, draft.License,
                sources, draft.Origin, draft.UpdatedAt, draft.Memberships);
            created.LinkExternal(draft.ExternalKey, draft.ExternalId);
            db.CatalogItems.Add(created);
            own[draft.Id] = created;
            inserted++;
        }
        await db.SaveChangesAsync(cancellationToken);
        return new CatalogWriteResult(inserted, updated, linkedNow, unchanged);
    }
}
