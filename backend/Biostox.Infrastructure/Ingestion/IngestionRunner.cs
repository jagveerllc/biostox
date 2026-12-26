using Biostox.Application.Catalogs;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Infrastructure.Catalogs;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// What one run of a source did (<see cref="Entries"/>: what a Catalogs source wrote; <see cref="Publications"/>: the
/// articles PubMed added to studies). <see cref="Skipped"/> counts
/// records that made no draft or that the classifier failed on; developments the store refused are in
/// <see cref="Written"/>'s <c>Rejected</c>.
/// </summary>
public sealed record SourceRunResult(string Key, int Pages, DevelopmentWriteResult Written, int Excluded, bool CaughtUp, string? Error,
    int Skipped = 0)
{
    public CatalogWriteResult Entries { get; init; } = CatalogWriteResult.None;

    public PublicationWriteResult Publications { get; init; } = PublicationWriteResult.None;
}

/// <summary>
/// Runs one source: takes its lease, fetches pages until the source is caught up, or has taken
/// <see cref="IngestionSource.MaxPagesPerRun"/> pages or <see cref="IngestionSource.MaxRunTime"/> (then it continues on
/// the next poll), writes each page with its cursor in one transaction, then releases
/// the lease and schedules the next run. A failure keeps the pages already written, records the error and backs
/// off; it never touches another source. A page's Catalogs entries (bio.tools) go through <see cref="ICatalogWriter"/>,
/// and its PubMed publications through <see cref="IDevelopmentWriter.UpsertPublicationsAsync"/>, in the same transaction. One bad development never holds a page back: it is skipped and counted.
/// </summary>
public sealed class IngestionRunner(IntelligenceDbContext db, IDevelopmentWriter writer, IClassifier classifier, SourceLeases leases,
    ICatalogWriter catalogs, ILogger<IngestionRunner> logger, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>How long a lease lasts; every page extends it.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(10);

    /// <summary>A source that keeps failing for this long is logged as an error on every further failure.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(1);

    /// <summary>The run has had its time (checked before each page, so the first page always runs).</summary>
    private bool OutOfTime(IngestionSource source, DateTimeOffset started) =>
        source.MaxRunTime is { } budget && _clock.GetUtcNow() - started >= budget;

    /// <summary>Runs <paramref name="source"/> if it is due and free; null when it isn't.</summary>
    public async Task<SourceRunResult?> RunAsync(IngestionSource source, string owner, CancellationToken cancellationToken)
    {
        var key = source.Adapter.Key;
        var state = await leases.TryTakeAsync(key, owner, Lease, cancellationToken);
        if (state is null)
            return null;

        var cursor = new SourceCursor(state.Cursor);
        var written = new DevelopmentWriteResult(0, 0, 0, 0, 0);
        var entries = CatalogWriteResult.None;
        var publications = PublicationWriteResult.None;
        var articleSource = false;
        int pages = 0, excluded = 0, skipped = 0;
        bool caughtUp = false, waiting = false;
        var started = _clock.GetUtcNow();
        try
        {
            while (pages < source.MaxPagesPerRun && !caughtUp && !waiting && !OutOfTime(source, started))
            {
                var page = await source.Adapter.FetchAsync(cursor, cancellationToken);
                pages++;
                skipped += page.Skipped;
                if (page.Notice is not null)
                    logger.LogWarning("Ingestion {Source}: {Notice}", key, page.Notice);
                var classified = new List<ClassifiedDraft>(page.Drafts.Count);
                foreach (var draft in page.Drafts)
                {
                    ClassificationResult result;
                    try
                    {
                        result = classifier.Classify(draft);
                    }
                    catch (Exception e)
                    {
                        logger.LogWarning(e, "Ingestion {Source}: could not classify {Id}; skipped", key, draft.Id);
                        skipped++;
                        continue;
                    }
                    if (result.Excluded)
                        excluded++;
                    else
                        classified.Add(new ClassifiedDraft(state.BackfilledAt is null ? draft with { IsBackfill = true } : draft,
                            result.Classification));
                }

                var next = page.Next ?? SourceCursor.Start;
                var (developments, catalogEntries, refusedEntries, articles) =
                    await WritePageAsync(key, owner, classified, page.Entries, page.Publications, next, cancellationToken);
                written += developments;
                entries += catalogEntries;
                publications += articles;
                articleSource |= page.Publications is not null;
                skipped += refusedEntries;
                cursor = next;
                caughtUp = page.Done;
                waiting = page.Waiting;
            }

            await leases.SucceedAsync(key, owner,
                written.Inserted + written.Updated + entries.Inserted + entries.Updated + publications.Inserted + publications.Updated,
                caughtUp || source.Paced ? source.Interval : TimeSpan.Zero, caughtUp, CancellationToken.None);
            var more = caughtUp ? "" : source.Paced ? "; continuing at the next interval" : "; continuing on the next poll";
            if (written.Rejected > 0)
                logger.LogWarning("Ingestion {Source}: the store refused {Rejected} records; the first: {Rejection}",
                    key, written.Rejected, written.FirstRejection);
            if (articleSource)
                logger.LogInformation(
                    "Ingestion {Source}: {Pages} pages, {Inserted} articles new to studies ({Changes} in their history), {Updated} updated, " +
                    "{Skipped} skipped, {Rejected} rejected{More}",
                    key, pages, publications.Inserted, publications.Changes, publications.Updated, skipped, publications.Rejected, more);
            else if (entries == CatalogWriteResult.None)
                logger.LogInformation(
                    "Ingestion {Source}: {Pages} pages, {Inserted} new, {Updated} updated ({Changes} tracked facts changed), {Unchanged} unchanged, " +
                    "{Excluded} out of scope, {Skipped} skipped, {Rejected} rejected{More}",
                    key, pages, written.Inserted, written.Updated, written.Changes, written.Unchanged, excluded, skipped, written.Rejected, more);
            else
                logger.LogInformation(
                    "Ingestion {Source}: {Pages} pages, Catalogs entries {Inserted} new, {Updated} updated, {Linked} linked to reviewed entries, " +
                    "{Unchanged} unchanged, {Skipped} skipped{More}",
                    key, pages, entries.Inserted, entries.Updated, entries.Linked, entries.Unchanged, skipped, more);
            return new SourceRunResult(key, pages, written, excluded, caughtUp, null, skipped) { Entries = entries, Publications = publications };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await leases.ReleaseAsync(key, owner, CancellationToken.None);
            throw;
        }
        catch (LeaseLostException)
        {
            logger.LogWarning("Ingestion {Source}: the lease expired during the run; another worker continues it", key);
            return new SourceRunResult(key, pages, written, excluded, false, "lease-lost", skipped) { Entries = entries, Publications = publications };
        }
        catch (Exception e)
        {
            var (code, message, retryAfter) = e is SourceFetchException fetch
                ? (fetch.Code, fetch.Message, fetch.RetryAfter)
                : ("failed", "The run failed; see the worker's log.", (TimeSpan?)null);
            if (e is SourceFetchException)
                logger.LogWarning("Ingestion {Source} failed after {Pages} pages: {Code}: {Message}", key, pages, code, message);
            else
                logger.LogError(e, "Ingestion {Source} failed after {Pages} pages", key, pages);
            // A passing failure is a warning. A source that has had no good run for a day needs someone to look at it.
            if (state.Failing && (state.LastSuccessAt is null || _clock.GetUtcNow() - state.LastSuccessAt > StaleAfter))
                logger.LogError("Ingestion {Source} has not succeeded since {LastSuccess}: {Code}: {Message}", key,
                    state.LastSuccessAt?.ToString("u") ?? "it was added", code, message);
            await leases.FailAsync(key, owner, $"{code}: {message}", state.RetryDelay(retryAfter), CancellationToken.None);
            return new SourceRunResult(key, pages, written, excluded, false, code, skipped) { Entries = entries, Publications = publications };
        }
    }

    /// <summary>
    /// One page and its cursor commit together, inside the context's execution strategy. When the store refuses the
    /// page's data, the page is written again one development and one Catalogs entry at a time: the developments it
    /// refuses are rejected, the entries it refuses skipped (and counted).
    /// </summary>
    private async Task<(DevelopmentWriteResult, CatalogWriteResult, int, PublicationWriteResult)> WritePageAsync(string key, string owner,
        IReadOnlyList<ClassifiedDraft> drafts, IReadOnlyList<CatalogDraft> entries, PublicationBatch? publications, SourceCursor next,
        CancellationToken cancellationToken)
    {
        var records = drafts.Count + entries.Count + (publications?.Publications.Count ?? 0);
        try
        {
            return await WriteAsync(key, owner, drafts, entries, publications, next, oneByOne: false, cancellationToken);
        }
        catch (Exception e) when (records > 0 && IsRefusedData(e))
        {
            logger.LogWarning(e, "Ingestion {Source}: the store refused a page; writing it one record at a time", key);
            return await WriteAsync(key, owner, drafts, entries, publications, next, oneByOne: true, cancellationToken);
        }
    }

    private Task<(DevelopmentWriteResult, CatalogWriteResult, int, PublicationWriteResult)> WriteAsync(string key, string owner,
        IReadOnlyList<ClassifiedDraft> drafts, IReadOnlyList<CatalogDraft> entries, PublicationBatch? publications, SourceCursor next, bool oneByOne,
        CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var result = new DevelopmentWriteResult(0, 0, 0, 0, 0);
            var catalogResult = CatalogWriteResult.None;
            var publicationResult = PublicationWriteResult.None;
            var refused = 0;
            if (!oneByOne)
            {
                if (drafts.Count > 0)
                    result = await writer.UpsertAsync(drafts, cancellationToken);
                if (entries.Count > 0)
                    catalogResult = await catalogs.UpsertAsync(entries, cancellationToken);
                if (publications is { Publications.Count: > 0 } or { Alerts.Count: > 0 })
                    publicationResult = await writer.UpsertPublicationsAsync(publications, cancellationToken);
            }
            else
            {
                // Held for the whole page: a lock taken inside a savepoint that rolls back is released with it.
                await DevelopmentRows.LockAsync(db, cancellationToken);
                if (entries.Count > 0)
                    await CatalogRows.LockAsync(db, cancellationToken);
                foreach (var draft in drafts)
                {
                    if (await OneAsync(transaction, () => writer.UpsertAsync([draft], cancellationToken), key, draft.Draft.Id, cancellationToken) is { } one)
                        result += one;
                    else
                        result += new DevelopmentWriteResult(0, 0, 0, 0, 1);
                }
                foreach (var entry in entries)
                {
                    if (await OneAsync(transaction, () => catalogs.UpsertAsync([entry], cancellationToken), key, entry.Id, cancellationToken) is { } one)
                        catalogResult += one;
                    else
                        refused++;
                }
                // A warning must survive even when a neighboring record needs a savepoint.
                if (publications is { Alerts.Count: > 0 })
                    publicationResult = await writer.UpsertPublicationsAsync(publications with { Publications = [] }, cancellationToken);
                foreach (var publication in publications?.Publications ?? [])
                {
                    var single = publications! with { Publications = [publication], Alerts = [] };
                    if (await OneAsync(transaction, () => writer.UpsertPublicationsAsync(single, cancellationToken), key,
                            $"{publication.DevelopmentId} PMID {publication.Pmid}", cancellationToken) is { } one)
                        publicationResult += one;
                    else
                        publicationResult += new PublicationWriteResult(0, 0, 0, 1);
                }
            }
            await leases.AdvanceAsync(key, owner, next.Value, Lease, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return (result, catalogResult, refused, publicationResult);
        });

    /// <summary>Writes one record in a savepoint; null (and the savepoint rolled back) when the store refuses it.</summary>
    private async Task<T?> OneAsync<T>(IDbContextTransaction transaction, Func<Task<T>> write, string key,
        string id, CancellationToken cancellationToken) where T : class
    {
        await transaction.CreateSavepointAsync("record", cancellationToken);
        try
        {
            var result = await write();
            await transaction.ReleaseSavepointAsync("record", cancellationToken);
            return result;
        }
        catch (Exception e) when (IsRefusedData(e))
        {
            await transaction.RollbackToSavepointAsync("record", cancellationToken);
            db.ChangeTracker.Clear();
            logger.LogWarning(e, "Ingestion {Source}: the store refused {Id}; skipped", key, id);
            return null;
        }
    }

    /// <summary>PostgreSQL refused a value (class 22, data exception) or a constraint (class 23): the data, not the store.</summary>
    private static bool IsRefusedData(Exception e)
    {
        for (var inner = e; inner is not null; inner = inner.InnerException)
        {
            if (inner is PostgresException { SqlState: ['2', '2' or '3', ..] })
                return true;
        }
        return false;
    }
}
