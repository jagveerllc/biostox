using Biostox.Application.Explore.Names;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore;

/// <summary>A page of cards, and whether more follow.</summary>
public sealed record ExplorePage(IReadOnlyList<ExploreCard> Items, bool HasMore);

/// <summary>An exported development: its card, source link, facts (JSON) and when Biostox first saw it.</summary>
public sealed record ExploreExportRow(ExploreCard Card, string Url, string FactsJson, DateTimeOffset FirstSeenAt);

/// <summary>The filtered set's size and counts.</summary>
public sealed record ExploreCounts(int Total, ExploreFacets Facets);

/// <summary>A page of subjects, the number matching, and the per-kind counts.</summary>
public sealed record ExploreSubjectsPage(int Total, IReadOnlyList<ExploreSubjectCount> Items, IReadOnlyDictionary<string, int> KindCounts);

/// <summary>One source key's stored developments, those new in the last day, and its ingestion state (if any).</summary>
public sealed record ExploreSourceActivity(string Key, int ItemCount, int NewLast24h, SourceState? State);

/// <summary>An FDA approval of a drug (<see cref="Number"/> is "NDA 214621"), and what its current label says it is for.</summary>
public sealed record DrugApproval(string Id, string Number, DateOnly Approved, IReadOnlyList<string> Products, int Ingredients,
    IReadOnlyList<string> Indications, string? LabelUrl, DateOnly? LabelDate);

/// <summary>
/// The development store's read side for Explore. Counts are SQL over indexed columns; nothing is filtered or
/// counted in memory. Workspace checks are the handlers'.
/// </summary>
public interface IExploreReader
{
    /// <summary>
    /// Cards after <paramref name="after"/> in <c>EventDate desc, Id asc</c> order, or with <paramref name="best"/> by how
    /// well they match <see cref="ExploreCriteria.Query"/> first.
    /// </summary>
    Task<ExplorePage> PageAsync(ExploreCriteria criteria, bool best, ExploreCursor? after, int take, CancellationToken cancellationToken);

    Task<ExploreCounts> CountsAsync(ExploreCriteria criteria, CancellationToken cancellationToken);

    /// <summary>The first <paramref name="take"/> matching developments in Explore's order, for export.</summary>
    Task<IReadOnlyList<ExploreExportRow>> ExportAsync(ExploreCriteria criteria, int take, CancellationToken cancellationToken);

    /// <summary>The subjects that the matching developments name. <paramref name="search"/> also finds one by its other names.</summary>
    Task<ExploreSubjectsPage> SubjectsAsync(ExploreCriteria criteria, string? search, SubjectKind? kind, int offset, int take,
        CancellationToken cancellationToken);

    /// <summary>A subject with its other names (its count left at 0), or the subject that another name's id means. Null when unknown.</summary>
    Task<ExploreSubjectCount?> SubjectAsync(string id, CancellationToken cancellationToken);

    /// <summary>The FDA's drug approvals that name the subject, newest first.</summary>
    Task<IReadOnlyList<DrugApproval>> ApprovalsAsync(string subject, CancellationToken cancellationToken);

    /// <summary>The matching studies by subject of the kind <paramref name="rows"/> and phase.</summary>
    Task<Landscape> LandscapeAsync(ExploreCriteria criteria, SubjectKind rows, int take, CancellationToken cancellationToken);

    Task<Funding> FundingAsync(ExploreCriteria criteria, FundingSort sort, int take, CancellationToken cancellationToken);

    Task<ExplorePlacesResult> PlacesAsync(ExploreCriteria criteria, int maxCells, CancellationToken cancellationToken);

    Task<IReadOnlyList<ExplorePlace>> CellAsync(ExploreCriteria criteria, string cellKey, CancellationToken cancellationToken);

    /// <summary>The item page (its <see cref="DevelopmentPage.Qualifier"/> left empty), or null for an unknown id.</summary>
    Task<DevelopmentPage?> DevelopmentAsync(string id, CancellationToken cancellationToken);

    /// <summary>Per source key: stored developments, those first seen after <paramref name="newSince"/>, and its state.</summary>
    Task<IReadOnlyList<ExploreSourceActivity>> SourcesAsync(DateTimeOffset newSince, CancellationToken cancellationToken);

    /// <summary>The stored ingestion source states.</summary>
    Task<IReadOnlyList<SourceState>> SourceStatesAsync(CancellationToken cancellationToken);

    /// <summary>What a text search looks for: its words, with the other names of the drugs and conditions among them.</summary>
    Task<IReadOnlyList<SearchTerm>> SearchTermsAsync(string query, CancellationToken cancellationToken);

    /// <summary>The id of the subject that <paramref name="id"/> means: itself, or for another name's id the subject it is a name of. Null when unknown.</summary>
    Task<string?> SubjectIdAsync(string id, CancellationToken cancellationToken);

    /// <summary>The names of known subjects by id.</summary>
    Task<IReadOnlyDictionary<string, string>> SubjectLabelsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken);

    Task<bool> PlaceExistsAsync(string placeKey, CancellationToken cancellationToken);
}
