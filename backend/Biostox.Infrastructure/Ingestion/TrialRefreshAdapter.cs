using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Microsoft.Extensions.Options;
using static Biostox.Application.Ingestion.TrialSweeps;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// Refresh by exact NCT number, regardless of age, current status or changes to the study's design: a few batches an
/// interval, in id order. The next sweep retries missing ids without deleting the last known record.
/// </summary>
public sealed class TrialRefreshAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock,
    IStudyDirectory studies, IReadOnlyList<string> anchors) : ISourceAdapter
{
    private const int BatchSize = 100;

    /// <summary>
    /// More than a batch: the registry gives a next page token with every full page, even when nothing follows it.
    /// </summary>
    private const int PageSize = BatchSize * 2;

    /// <summary>How often the next <see cref="BatchesPerRun"/> batches are read: about 48,000 studies a day.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    public const int BatchesPerRun = 5;

    public string Key => RefreshKey;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var state = Read<Refresh>(cursor.Value) ?? new Refresh();
        var stored = await studies.NextAsync(state.After, BatchSize + 1, cancellationToken);
        var known = stored.Select(s => s.DevelopmentId).Concat(anchors.Select(DevelopmentIds.ClinicalTrial))
            .Where(id => string.CompareOrdinal(id, state.After) > 0 && IStudyDirectory.Nct(id) is not null)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(BatchSize + 1).ToList();
        var ids = known.Take(BatchSize).Select(id => IStudyDirectory.Nct(id)!).ToHashSet(StringComparer.Ordinal);
        var drafts = new List<DevelopmentDraft>();
        var skipped = 0;
        if (ids.Count > 0)
        {
            var url = ClinicalTrialsAdapter.StudiesUrl(options.Value.Sources.ClinicalTrials.BaseUrl, PageSize,
                "filter.ids=" + string.Join(',', ids), null);
            var body = await http.GetAsync(Key, ClinicalTrialsAdapter.Label, url, "application/json", cancellationToken);
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var page = ClinicalTrialsAdapter.ReadStudies(body, null, today);
            drafts = page.Drafts.Where(d => ids.Contains(d.NativeId))
                .GroupBy(d => d.Id)
                .Select(g => g.OrderBy(d => d.Facts[DevelopmentFacts.LastUpdatedDate]?.ToString(), StringComparer.Ordinal).Last())
                .Select(d => d with { IsBackfill = true }).ToList();
            // A token means there may be more. It only matters while a requested study is still to come.
            if (page.Token is not null && drafts.Count + page.Skipped < ids.Count)
                throw new SourceFetchException("invalid-response", "ClinicalTrials.gov returned a partial batch of requested studies.");
            skipped = page.Skipped + page.Drafts.Count - drafts.Count;
        }

        var missing = state.Missing + ids.Count - drafts.Count;
        var more = known.Count > BatchSize;
        var next = more
            ? state with { After = known[BatchSize - 1], Checked = state.Checked + ids.Count, Missing = missing }
            : new Refresh(Completed: clock.GetUtcNow(), LastMissing: missing);
        return new SourcePage(drafts, Write(next), Done: !more, skipped);
    }
}
