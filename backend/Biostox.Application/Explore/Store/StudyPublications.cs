using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore.Store;

/// <summary>
/// A journal article PubMed indexes under a stored study's NCT number: the study's id (<c>ctg-nct…</c>), the PMID,
/// the article's title and journal, its publication date as precise as PubMed gives it (<c>2021-02-04</c>,
/// <c>2021-02</c> or <c>2021</c>) and its DOI. Source text: the writer cleans and cuts it.
/// </summary>
public sealed record StudyPublicationDraft(string DevelopmentId, string Pmid, string Title, string? Journal, string? PublishedOn, string? Doi);

/// <summary>
/// One PubMed page: the publications found for some stored studies. A publication new to a study that was first seen
/// before <see cref="ChangesFrom"/> is news, recorded as a <see cref="DevelopmentFacts.ResultsPublished"/> change in
/// the study's history; null (the source's first sweep) records none, so a first sweep never floods New.
/// </summary>
public sealed record PublicationBatch(IReadOnlyList<StudyPublicationDraft> Publications, DateTimeOffset? ChangesFrom)
{
    public IReadOnlySet<string> Backfill { get; init; } = new HashSet<string>();
    public IReadOnlyList<PublicationAlert> Alerts { get; init; } = [];
}

public sealed record PublicationAlert(string Pmid, PublicationWarning Warning);

/// <summary>What a publication write did: articles added to studies, updated, and history entries recorded.</summary>
public sealed record PublicationWriteResult(int Inserted, int Updated, int Changes, int Rejected)
{
    public static PublicationWriteResult None { get; } = new(0, 0, 0, 0);

    public static PublicationWriteResult operator +(PublicationWriteResult a, PublicationWriteResult b) =>
        new(a.Inserted + b.Inserted, a.Updated + b.Updated, a.Changes + b.Changes, a.Rejected + b.Rejected);
}

/// <summary>A stored clinical study the PubMed source asks about: its id and NCT number.</summary>
public sealed record StoredStudy(string DevelopmentId, string Nct);

/// <summary>The stored clinical studies with an NCT number, in id order, for the PubMed source's sweep.</summary>
public interface IStudyDirectory
{
    /// <summary>Up to <paramref name="take"/> studies whose id sorts after <paramref name="after"/> (null: from the first).</summary>
    Task<IReadOnlyList<StoredStudy>> NextAsync(string? after, int take, CancellationToken cancellationToken);

    /// <summary>The NCT number in a study id (<c>ctg-nct04368728</c> → <c>NCT04368728</c>), or null.</summary>
    public static string? Nct(string developmentId) =>
        developmentId.Length == 15 && developmentId.StartsWith("ctg-nct", StringComparison.Ordinal) && developmentId[7..].All(char.IsAsciiDigit)
            ? "NCT" + developmentId[7..]
            : null;
}
