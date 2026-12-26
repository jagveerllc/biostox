using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore;

/// <summary>A record kind as Explore names it: the <see cref="DevelopmentKind"/> name and a label.</summary>
public sealed record ExploreKind(string Id, string Label);

/// <summary>
/// The record kinds Explore filters and counts by (the <c>k:</c> facet keys), in the order it lists them: what a
/// record is, which says what it does and doesn't establish (<see cref="RecordQualifiers"/>).
/// </summary>
public static class RecordKinds
{
    public static IReadOnlyList<ExploreKind> All { get; } = Array.AsReadOnly<ExploreKind>(
    [
        new(nameof(DevelopmentKind.ClinicalStudy), "Clinical studies"),
        new(nameof(DevelopmentKind.ResearchAward), "Research awards"),
        new(nameof(DevelopmentKind.Approval), "Approvals"),
        new(nameof(DevelopmentKind.FdaDate), "FDA dates"),
        new(nameof(DevelopmentKind.Preprint), "Preprints"),
        new(nameof(DevelopmentKind.Filing), "SEC filings"),
        new(nameof(DevelopmentKind.News), "News"),
        new(nameof(DevelopmentKind.Announcement), "Announcements")
    ]);

    public static bool IsKind(string id) => All.Any(k => k.Id == id);

    /// <summary><paramref name="kinds"/> (known ids) in <see cref="All"/>'s order.</summary>
    public static IReadOnlyList<string> InOrder(IEnumerable<string> kinds)
    {
        var set = kinds.ToHashSet(StringComparer.Ordinal);
        return All.Select(k => k.Id).Where(set.Contains).ToList();
    }
}
