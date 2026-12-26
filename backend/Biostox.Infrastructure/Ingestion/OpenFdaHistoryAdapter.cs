using Biostox.Application.Explore;
using Biostox.Application.Ingestion;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// openFDA's original approvals of every earlier year, so a drug's page can say when it was first approved. One sweep
/// reads the whole range (<see cref="From"/> to where <see cref="OpenFdaAdapter"/> begins) in about 65 pages, and a new
/// one starts every <see cref="Interval"/>, because labels change and FDA corrects old records too.
/// </summary>
public sealed class OpenFdaHistoryAdapter(SourceClient http, IOptions<IngestionOptions> options, TimeProvider clock, IGazetteer gazetteer)
    : ISourceAdapter
{
    /// <summary>The year U.S. drugs first needed an application.</summary>
    public static readonly DateOnly From = new(1938, 1, 1);

    public static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    private static readonly AwardWindow Start = new(From, 365 * 200, 0, 0);

    public string Key => ExploreSources.HistoryOf(ExploreSources.OpenFdaKey);

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var until = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime).AddDays(-OpenFdaAdapter.OverlapDays);
        var window = AwardWindow.Read(cursor) is { Part: < OpenFdaAdapter.Parts } stored && stored.From <= until ? stored : Start;
        var body = await http.GetAsync(Key, OpenFdaAdapter.Label, OpenFdaAdapter.Url(options.Value.Sources.OpenFda.BaseUrl, window, until),
            "application/json", cancellationToken, notFoundIsAnswer: true);
        var page = OpenFdaAdapter.Parse(body, window, until, gazetteer);
        var drafts = page.Drafts.Where(d => d.EventDate <= until).Select(d => d with { IsBackfill = true }).ToList();
        await OpenFdaLabels.AddAsync(http, Key, options.Value.Sources.OpenFda.BaseUrl, drafts, cancellationToken);
        return page with
        {
            Drafts = drafts,
            Next = page.Done ? Start.ToCursor() : page.Next
        };
    }
}
