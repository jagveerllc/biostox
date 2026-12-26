using Biostox.Application.Explore.Store;

namespace Biostox.Application.Ingestion;

/// <summary>
/// Where a source continues from: an adapter-defined value (stored in <c>SourceStates.Cursor</c>), or
/// <see cref="Start"/> for the first run, which begins as far back as the adapter says.
/// </summary>
public sealed record SourceCursor(string? Value)
{
    public static SourceCursor Start { get; } = new((string?)null);
}

/// <summary>
/// One page of drafts and the cursor after it. When <see cref="Done"/>, the source is caught up and
/// <see cref="Next"/> is where its next scheduled run starts. A source that feeds Catalogs (bio.tools) returns
/// <see cref="Entries"/> instead of developments, and PubMed <see cref="Publications"/> of stored studies; the runner
/// writes them in the page's transaction.
/// <see cref="Skipped"/> counts the page's records that made neither (incomplete, unreadable or dated ahead).
/// </summary>
public sealed record SourcePage(IReadOnlyList<DevelopmentDraft> Drafts, SourceCursor? Next, bool Done, int Skipped = 0)
{
    public IReadOnlyList<Catalogs.CatalogDraft> Entries { get; init; } = [];

    public PublicationBatch? Publications { get; init; }

    /// <summary>Something the operator should see in the log about this page (a sweep that had to go back); null for most.</summary>
    public string? Notice { get; init; }

    /// <summary>The source can't start yet (it waits for another one): the run ends and the next poll tries again.</summary>
    public bool Waiting { get; init; }
}

/// <summary>A source of developments. Fetches go through <c>SourceClient</c>.</summary>
public interface ISourceAdapter
{
    /// <summary>The source key, e.g. <c>ctgov</c> or <c>feed:&lt;id&gt;</c>; docs/sources.md lists them all.</summary>
    string Key { get; }

    Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken);
}

/// <summary>
/// A fetch that failed in a way the source's status shows: a short <see cref="Code"/> (<c>http-503</c>,
/// <c>invalid-response</c>, ...) and a message with no stack trace or internal URL. <see cref="RetryAfter"/> is the
/// source's own wait, which the backoff honours.
/// </summary>
public sealed class SourceFetchException(string code, string message, TimeSpan? retryAfter = null, Exception? inner = null)
    : Exception(message, inner)
{
    public string Code { get; } = code;

    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>
/// A source the scheduler runs: its adapter, how often, and how many pages and how long (null: no limit) one run may
/// take. A run that stops before the source is caught up goes on at the next poll, or, when <paramref name="Paced"/>, at
/// the next interval.
/// </summary>
public sealed record IngestionSource(ISourceAdapter Adapter, TimeSpan Interval, int MaxPagesPerRun, TimeSpan? MaxRunTime = null, bool Paced = false);
