using Biostox.Application.Catalogs;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Names;
using Biostox.Domain.Intelligence;
using Jagveer.Platform.Contracts;
using Jagveer.Platform.Runtime.Database;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Intelligence;

public sealed class SubjectNameSuggestionStore(IntelligenceDbContext db) : ISubjectNameSuggestionStore
{
    private static readonly ListOrder<SubjectNameSuggestion> Newest =
        ListOrder<SubjectNameSuggestion>.ByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id);

    public async Task<ListPage<SubjectNameSuggestionView>> PageAsync(string status, string? cursor, int? limit, CancellationToken cancellationToken)
    {
        var page = await Newest.PageAsync(db.SubjectNameSuggestions.AsNoTracking().Where(s => s.Status == status), cursor, limit, cancellationToken);
        return page.With(await ViewsAsync(page.Items, cancellationToken));
    }

    public async Task<SubjectNameSuggestionView?> DecideAsync(Guid id, bool approve, Guid reviewer, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var suggestion = await db.SubjectNameSuggestions.SingleOrDefaultAsync(s => s.Id == id && s.Status != SubjectNameSuggestionStatus.Unknown, cancellationToken);
        if (suggestion is null)
            return null;
        suggestion.Decide(approve, reviewer, now);
        await db.SaveChangesAsync(cancellationToken);
        return (await ViewsAsync([suggestion], cancellationToken)).Single();
    }

    /// <summary>The suggestions with how many records write each name. A drug's name can also be a product's.</summary>
    private async Task<IReadOnlyList<SubjectNameSuggestionView>> ViewsAsync(IReadOnlyList<SubjectNameSuggestion> rows, CancellationToken cancellationToken)
    {
        static string[] ids(SubjectNameSuggestion s) =>
            s.Kind == SubjectKind.Intervention ? [SubjectKey.Id(s.Kind, s.Name), SubjectKey.Id(SubjectKind.Product, s.Name)] : [SubjectKey.Id(s.Kind, s.Name)];
        var names = rows.SelectMany(ids).ToList();
        var records = await db.DevelopmentSubjects.Where(ds => names.Contains(ds.NameId)).GroupBy(ds => ds.NameId)
            .Select(g => new { g.Key, Count = g.Select(ds => ds.DevelopmentId).Distinct().Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        return rows.Select(s => new SubjectNameSuggestionView(s.Id, s.Kind, s.Name, s.SubjectLabel, s.Reason, s.Model,
            ids(s).Sum(id => records.GetValueOrDefault(id)), s.Status, s.CreatedAt, s.ReviewedAt)).ToList();
    }
}
