using Biostox.Application.Explore;
using Biostox.Application.Explore.Names;
using Biostox.Domain.Intelligence;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Intelligence;

/// <summary>Reads the known names (<see cref="SubjectName"/>): what a search means, and what a subject is also called.</summary>
internal static class SubjectNameReader
{
    private const int MaxOtherNames = 4;

    /// <summary>The parts of a text search, each with the other names of the drug or condition it names.</summary>
    public static async Task<IReadOnlyList<SearchTerm>> SearchTermsAsync(this IntelligenceDbContext db, string query, CancellationToken ct)
    {
        var keys = SubjectNameSearch.Keys(query);
        if (keys.Count == 0)
            return [new SearchTerm(query)];
        var rows = await db.SubjectNames.AsNoTracking().Where(asked => keys.Contains(asked.Key))
            .Join(db.Subjects, asked => asked.SubjectId, s => s.Id, (asked, s) => new { asked.Key, s.Id, s.Label })
            .Join(db.SubjectNames, asked => asked.Id, n => n.SubjectId, (asked, n) => new { asked.Key, Means = asked.Label, NameKey = n.Key, Name = n.Label })
            .OrderBy(r => r.Means).ThenBy(r => r.NameKey).ToListAsync(ct);
        var things = rows.ToLookup(r => r.Key);
        return SubjectNameSearch.Terms(query, key => things.Contains(key) ? (things[key].First().Means, things[key].Select(r => r.Name).ToList()) : null);
    }

    /// <summary>The criteria with the names in their text search.</summary>
    public static async Task<ExploreCriteria> WithNamesAsync(this IntelligenceDbContext db, ExploreCriteria criteria, CancellationToken ct) =>
        criteria is { Query: { } query, Terms: null } ? criteria with { Terms = await db.SearchTermsAsync(query, ct) } : criteria;

    /// <summary>
    /// Up to four other names of each subject: those that contain <paramref name="search"/> first, then those that most
    /// records use.
    /// </summary>
    public static async Task<ILookup<string, string>> OtherNamesAsync(this IntelligenceDbContext db, IReadOnlyCollection<string> subjectIds, string? search,
        CancellationToken ct)
    {
        var names = await db.SubjectNames.AsNoTracking().Where(n => subjectIds.Contains(n.SubjectId))
            .Join(db.Subjects, n => n.SubjectId, s => s.Id, (n, s) => new { n.SubjectId, n.Kind, n.Key, n.Label, Subject = s.Label }).ToListAsync(ct);
        var named = names.Select(n => n.SubjectId).Distinct().ToList();
        var written = await db.Subjects.AsNoTracking().Where(s => s.SameAsId != null && named.Contains(s.SameAsId))
            .Select(s => new { SubjectId = s.SameAsId!, s.Kind, s.Label, Records = db.DevelopmentSubjects.Count(d => d.NameId == s.Id) }).ToListAsync(ct);
        var records = written.GroupBy(w => (w.SubjectId, SubjectNameKey.Of(SubjectNameParser.Plain(SubjectNameParser.GroupOf(w.Kind) ?? w.Kind, w.Label))))
            .ToDictionary(g => g.Key, g => g.Sum(w => w.Records));
        var searched = search is null ? "" : SubjectNameKey.Of(search);
        return names.Where(n => n.Key != SubjectNameKey.Of(n.Subject))
            .OrderByDescending(n => searched.Length > 0 && n.Key.Contains(searched, StringComparison.Ordinal))
            .ThenByDescending(n => records.GetValueOrDefault((n.SubjectId, n.Key))).ThenBy(n => n.Label.Length).ThenBy(n => n.Label, StringComparer.Ordinal)
            .GroupBy(n => n.SubjectId).SelectMany(g => g.Take(MaxOtherNames)).ToLookup(n => n.SubjectId, n => n.Label);
    }
}
