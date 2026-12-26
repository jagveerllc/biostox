using Biostox.Application.Explore;
using Biostox.Application.Ingestion;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>A search of research awards by date, for its own runs and for <see cref="AwardHistoryAdapter"/>.</summary>
public interface IAwardSource : ISourceAdapter
{
    /// <summary>The page at <paramref name="window"/> of the awards up to <paramref name="until"/>, asked for in the name of <paramref name="key"/>.</summary>
    Task<SourcePage> ReadAsync(string key, AwardWindow window, DateOnly until, CancellationToken cancellationToken);
}

/// <summary>
/// The awards of the last <see cref="Years"/> years, so that funding says who is paid for a topic and not only whose award
/// is new. One sweep reads them up to <see cref="RecentDays"/> ago, which the regular source covers, and a new one starts
/// every <see cref="Interval"/>, because amounts and end dates of running awards change.
/// </summary>
public sealed class AwardHistoryAdapter(IAwardSource awards, TimeProvider clock) : ISourceAdapter
{
    public const int Years = 3;

    /// <summary>The newest awards, left to the regular source, which marks them as new.</summary>
    public const int RecentDays = 30;

    public static readonly TimeSpan Interval = TimeSpan.FromDays(30);

    public string Key => ExploreSources.HistoryOf(awards.Key);

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var until = today.AddDays(-RecentDays);
        var start = AwardWindow.Starting(today.AddYears(-Years));
        var window = AwardWindow.Read(cursor) is { } stored && stored.From <= until ? stored : start;
        var page = await awards.ReadAsync(Key, window, until, cancellationToken);
        return page with
        {
            Drafts = page.Drafts.Select(d => d with { IsBackfill = true }).ToList(),
            Next = page.Done ? SourceCursor.Start : page.Next
        };
    }
}
