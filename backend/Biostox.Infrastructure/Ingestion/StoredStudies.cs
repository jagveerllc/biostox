using System.Text.RegularExpressions;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>The stored ClinicalTrials.gov studies (<c>ctg-nct########</c>) in id order, read on every call.</summary>
public sealed class StoredStudies(IServiceScopeFactory scopes) : ITrialDirectory
{
    public async Task<DateOnly?> LiveFromAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
        var cursor = await db.SourceStates.AsNoTracking().Where(s => s.Key == ExploreSources.ClinicalTrials)
            .Select(s => s.Cursor).SingleOrDefaultAsync(cancellationToken);
        return ClinicalTrialsAdapter.Cursor.Read(new SourceCursor(cursor))?.Horizon;
    }

    public async Task<IReadOnlySet<string>> KnownAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
            return new HashSet<string>();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
        return await db.Developments.AsNoTracking().Where(d => ids.Contains(d.Id)).Select(d => d.Id).ToHashSetAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<StoredStudy>> NextAsync(string? after, int take, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
        var from = after ?? "";
        // Both refresh and PubMed treat a short page as the end of a sweep. Filter legacy malformed
        // study identifiers in PostgreSQL before taking the page, so later studies remain reachable.
        var ids = await db.Developments.AsNoTracking()
            .Where(d => d.Kind == DevelopmentKind.ClinicalStudy && Regex.IsMatch(d.Id, "^ctg-nct[0-9]{8}$")
                && string.Compare(d.Id, from) > 0)
            .OrderBy(d => d.Id)
            .Select(d => d.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        return ids.Select(id => IStudyDirectory.Nct(id) is { } nct ? new StoredStudy(id, nct) : null).OfType<StoredStudy>().ToList();
    }
}
