using System.Text.Json;
using Biostox.Application.Ingestion;
using Biostox.Application.Programs;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore;

/// <summary>A result card: <see cref="Summary"/> is at most 280 characters.</summary>
public sealed record ExploreCard(
    string Id,
    DevelopmentKind Kind,
    string Title,
    DateOnly Date,
    string Publisher,
    string Summary,
    IReadOnlyList<string> Domains,
    IReadOnlyList<string> StructureIds,
    int PlaceCount,
    IReadOnlyList<string> Companies,
    bool Enriched);

public sealed record ExploreCompanyCount(string Symbol, string Exchange, string Name, int Count);

/// <summary>
/// Counts over the filtered set. <see cref="Lenses"/>: <c>network</c> is the total, <c>globe</c> the records with
/// a place, <c>markets</c> those with an issuer, a structure lens those with a structure in it. <see cref="Domains"/>
/// ignores the domains filter, <see cref="Kinds"/> the kinds filter and each group of <see cref="Study"/> its own, so
/// every choice stays selectable.
/// </summary>
public sealed record ExploreFacets(
    IReadOnlyDictionary<string, int> Lenses,
    IReadOnlyDictionary<string, int> Structures,
    IReadOnlyDictionary<string, int> Domains,
    IReadOnlyList<ExploreCompanyCount> Companies,
    IReadOnlyDictionary<string, int> Kinds,
    IReadOnlyDictionary<string, int> Study);

/// <summary>The Sources line: the newest successful sync of the enabled sources, how many there are, how many fail.</summary>
public sealed record ExploreFreshness(DateTimeOffset? UpdatedAt, int Sources, int Failing);

/// <summary><see cref="Facets"/> is computed for the first page only (no cursor); later pages carry null.</summary>
public sealed record ExploreResult(
    int Total,
    IReadOnlyList<ExploreCard> Items,
    string? NextCursor,
    ExploreFacets? Facets,
    ExploreFreshness Freshness)
{
    /// <summary>The drugs and conditions that the search text names. Records that use another name of one match too.</summary>
    public IReadOnlyList<string> SearchedNames { get; init; } = [];
    /// <summary>When nothing matches a search text that is no name: the names it is closest to, such as the right spelling.</summary>
    public IReadOnlyList<ExploreName> ClosestNames { get; init; } = [];
    /// <summary>The names of the subjects that the filters <c>subject</c> and <c>with</c> mean.</summary>
    public string? SubjectLabel { get; init; }
    public string? WithLabel { get; init; }
}

/// <summary>A drug, condition, organization or another subject by its id.</summary>
public sealed record ExploreName(string Id, string Label);

/// <summary>A subject and how many records name it; <see cref="AlsoCalled"/> has other names that a drug or condition goes by.</summary>
public sealed record ExploreSubjectCount(string Id, string Label, SubjectKind Kind, int Count, IReadOnlyList<string> AlsoCalled)
{
    public OrganizationIdentity? Identity => Kind == SubjectKind.Organization ? OrganizationDirectory.Resolve(Label) : null;
}

/// <summary>
/// Subjects named by the filtered developments, most frequent first. <see cref="KindCounts"/> counts them per kind
/// with the search applied and the kind not, for the kind tabs. <see cref="SubjectId"/> is the subject the filter means:
/// another id than the filter's when that is the id of another name.
/// </summary>
public sealed record ExploreSubjectsResult(
    int Total,
    IReadOnlyList<ExploreSubjectCount> Items,
    IReadOnlyDictionary<string, int> KindCounts,
    string? NextCursor,
    string? SubjectId = null);

/// <summary>A globe cluster: developments with a place in the 0.1° cell, positioned at their places' mean.</summary>
public sealed record ExplorePlaceCell(string Key, double Latitude, double Longitude, int Count, string Label);

public sealed record ExplorePlacesResult(int Located, IReadOnlyList<ExplorePlaceCell> Cells);

/// <summary>A place (rounded to 4 decimal places) inside a cell, for the <c>place</c> filter.</summary>
public sealed record ExplorePlace(string Key, string Label, int Count);

public sealed record DevelopmentEvidenceView(string Text, string Kind, string Locator);

public sealed record DevelopmentAssociationView(string StructureId, string Lens, string Basis, string Role, string Context,
    string Explanation, string Locator, string? MatchedText);

/// <summary>
/// A subject as its source writes it. <see cref="Means"/> is the name Biostox lists it under when that is another one:
/// a study of "MK-3475" is listed under pembrolizumab.
/// </summary>
public sealed record DevelopmentSubjectView(string Id, string Label, SubjectKind Kind, string Relation, string? Means = null)
{
    public OrganizationIdentity? Identity => Kind == SubjectKind.Organization ? OrganizationDirectory.Resolve(Label) : null;
}

public sealed record DevelopmentPlaceView(string Key, string Label, double Latitude, double Longitude, string Role, string Context,
    string Precision);

public sealed record DevelopmentCompanyView(string Symbol, string Exchange, string Name, string Role, string SourceUrl, string Basis);

public sealed record DevelopmentEnrichmentView(string Provider, string Model, string PromptVersion, DateTimeOffset ProcessedAt);

/// <summary>
/// The item page. <see cref="Facts"/> is the record's own JSON object; <see cref="Qualifier"/> says
/// once what this kind of record does and doesn't establish; <see cref="Related"/> are up to six developments
/// sharing the most subjects. Every text is as the source gave it: render it as text, never as HTML.
/// </summary>
public sealed record DevelopmentPage(
    string Id,
    DevelopmentKind Kind,
    string Title,
    DateOnly Date,
    string Summary,
    string Url,
    string Publisher,
    string License,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset ChangedAt,
    IReadOnlyList<string> Domains,
    JsonElement Facts,
    DevelopmentEvidenceView Evidence,
    IReadOnlyList<DevelopmentAssociationView> Associations,
    IReadOnlyList<DevelopmentSubjectView> Subjects,
    IReadOnlyList<DevelopmentPlaceView> Places,
    IReadOnlyList<DevelopmentCompanyView> Companies,
    DevelopmentEnrichmentView? Enrichment,
    string Qualifier,
    IReadOnlyList<ExploreCard> Related,
    IReadOnlyList<DevelopmentChangeView>? Changes = null)
{
    public IReadOnlyList<ProgramLink> Programs => ProgramRegistry.ForDevelopment(Id);

    /// <summary>A study's "Results published": the articles PubMed indexes under its NCT number, newest first.</summary>
    public IReadOnlyList<StudyPublicationView>? Publications { get; init; }
}

/// <summary>A tracked fact's change (<see cref="Store.TrackedFacts"/>): which fact, its values as text, and when it was seen.</summary>
public sealed record DevelopmentChangeView(string Field, string? Before, string? After, DateTimeOffset DetectedAt);

/// <summary>
/// An article PubMed indexes under a study's NCT number: its PMID (the PubMed page is
/// <c>https://pubmed.ncbi.nlm.nih.gov/{pmid}/</c>), title, journal, date (<c>2021-02-04</c>, <c>2021-02</c> or
/// <c>2021</c>), DOI, and when Biostox found it. Source text: render it as text.
/// </summary>
public sealed record StudyPublicationView(string Pmid, string Title, string? Journal, string? PublishedOn, string? Doi, DateTimeOffset FirstSeenAt);

public sealed record ExploreDomainView(string Id, string Label);

public sealed record ExploreTaxonomyView(int Revision, IReadOnlyList<ExploreLens> Lenses, IReadOnlyList<ExploreStructure> Structures,
    IReadOnlyList<ExploreDomainView> Domains, IReadOnlyList<ExploreKind> Kinds, IReadOnlyList<StudyFilter> Study);

/// <summary>
/// A source's status for the Sources drawer. <see cref="LastError"/> is a short message for people and
/// <see cref="Code"/> its code (<c>http-503</c>, …), set only while the source is failing. <see cref="Area"/>
/// says what <see cref="ItemCount"/> counts: developments (<c>explore</c>) or Catalogs entries (<c>catalogs</c>).
/// <see cref="NewLast24h"/> leaves out a source's first-run backfill and the bundled collection.
/// </summary>
public sealed record ExploreSourceStatus(
    string Key,
    string Label,
    string Publisher,
    string Area,
    bool Enabled,
    DateTimeOffset? LastSuccessAt,
    DateTimeOffset? LastAttemptAt,
    string? LastError,
    string? Code,
    int ItemCount,
    int NewLast24h,
    DateTimeOffset? NextRunAt,
    string Terms)
{
    public TrialCoverage? TrialCoverage { get; init; }
}

/// <summary>Separate coverage for the live stream, the older active-study sweep and the by-id refresh.</summary>
public sealed record TrialCoverage(DateOnly? LiveFrom, bool LiveCaughtUp, DateOnly? ActiveFrom,
    DateOnly? Target, DateOnly? ActiveChecked, DateTimeOffset? RefreshCompletedAt, int RefreshChecked, int? Missing,
    string? HistoryError, string? RefreshError)
{
    /// <summary>What the older-study sweep is loading now; null once everything is in and it only checks for changes.</summary>
    public TrialPass? Loading { get; init; }

    /// <summary>How far back the companies' studies have been read while they load.</summary>
    public DateOnly? LoadedFrom { get; init; }
}
