namespace Biostox.Application.Explore.Store;

/// <summary>
/// Writes developments into the store. Every call runs in one transaction: the caller's, when it
/// has one open on the scoped Intelligence context (so a page and its cursor commit together), or its own.
/// Writes are serialized across processes, so the seed import and a worker never interleave.
/// </summary>
public interface IDevelopmentWriter
{
    /// <summary>
    /// Inserts new developments, first seen at a time later than every stored <c>FirstSeenAt</c> (taken under the
    /// write lock, which is held until commit, so first-seen times follow commit order); for an existing id from the
    /// same source, updates it (and its <c>ChangedAt</c>)
    /// when the content hash differs, or only its classification when that is older than
    /// <see cref="ExploreTaxonomy.ClassificationRevision"/>. Subjects, places and alias issuer links are replaced;
    /// rule associations are replaced by <see cref="ClassifiedDraft.Classification"/>; curated and AI associations
    /// and curated issuer links stay. An id that belongs to another source is skipped. Trials keep the newest
    /// registry update, preprints the highest version, including within one batch. Invalid drafts (bad id,
    /// missing title or URL, a URL that isn't http(s)) are rejected; control characters and lone surrogates are
    /// removed from text, over-long text is cut at the column limit; places with impossible coordinates are dropped.
    /// </summary>
    Task<DevelopmentWriteResult> UpsertAsync(IReadOnlyList<ClassifiedDraft> drafts, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the rule-based domains and associations of stored developments (curated and AI ones stay) and
    /// records the revision; returns how many it changed. Checked under the write lock, a development already at
    /// that revision or later, or whose content no longer has the reclassification's
    /// <see cref="DevelopmentReclassification.ContentHash"/>, is left alone, as are unknown ids. Doesn't change
    /// <c>ChangedAt</c>.
    /// </summary>
    Task<int> ReclassifyAsync(IReadOnlyList<DevelopmentReclassification> reclassifications, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds the articles PubMed indexes under stored studies (<see cref="PublicationBatch"/>), or takes PubMed's current
    /// title, journal, date and DOI for one already stored. A study that isn't stored, or isn't a clinical study, and an
    /// invalid draft (bad PMID, no title) are rejected. An article new to a study first seen before
    /// <see cref="PublicationBatch.ChangesFrom"/> is also a <see cref="DevelopmentFacts.ResultsPublished"/> change, stamped
    /// like the developments' own changes, so New and the study's history list it. Nothing is ever removed.
    /// </summary>
    Task<PublicationWriteResult> UpsertPublicationsAsync(PublicationBatch batch, CancellationToken cancellationToken = default);
}

/// <summary>A verified issuer an organization name matched.</summary>
public sealed record IssuerMatch(string Symbol, string Exchange, string Name, string MatchedLabel);

/// <summary>The verified issuers: exact matches of normalized organization names on their aliases.</summary>
public interface IIssuerDirectory
{
    /// <summary>The issuers whose aliases equal one of <paramref name="labels"/> after <see cref="SubjectKey.Normalize"/>.</summary>
    Task<IReadOnlyList<IssuerMatch>> MatchAsync(IReadOnlyCollection<string> labels, CancellationToken cancellationToken = default);
}
