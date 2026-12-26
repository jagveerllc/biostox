using Biostox.Application.Explore;
using Microsoft.Extensions.Options;

namespace Biostox.Application.Ingestion;

/// <summary>
/// The sources Explore names (its Sources drawer and freshness line), from the ingestion settings: the API
/// sources, each configured feed, PubMed (articles of stored studies), bio.tools (a Catalogs source) and the bundled collection. A source is enabled when ingestion and the
/// source both are.
/// </summary>
public sealed class IngestionSourceRegistry(IOptions<IngestionOptions> options) : IExploreSourceRegistry
{
    private readonly Lazy<IReadOnlyList<ExploreSource>> _sources = new(() => Build(options.Value));

    public IReadOnlyList<ExploreSource> Sources => _sources.Value;

    private static IReadOnlyList<ExploreSource> Build(IngestionOptions options)
    {
        var on = options.Enabled;
        var sources = new List<ExploreSource>
        {
            ExploreSources.ClinicalTrialsGov(on && options.Sources.ClinicalTrials.Enabled),
            ExploreSources.NihReporter(on && options.Sources.NihReporter.Enabled),
            ExploreSources.NsfAwards(on && options.Sources.Nsf.Enabled),
            ExploreSources.OpenFda(on && options.Sources.OpenFda.Enabled),
            ExploreSources.BioRxiv(on && options.Sources.BioRxiv.Enabled),
            ExploreSources.MedRxiv(on && options.Sources.MedRxiv.Enabled),
            ExploreSources.SecFilings(on && options.Sources.Sec.Active),
            ExploreSources.FdaMeetings(on && options.Sources.FdaMeetings.Enabled)
        };
        sources.AddRange(options.Feeds.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => new ExploreSource(
            FeedSources.Key(f.Key), string.IsNullOrWhiteSpace(f.Value.Label) ? f.Value.Publisher : f.Value.Label, f.Value.Publisher,
            on && f.Value.Enabled, f.Value.Terms)));
        sources.Add(ExploreSources.PubMed(on && options.Sources.PubMed.Enabled));
        sources.Add(ExploreSources.BioTools(on && options.Sources.BioTools.Enabled));
        sources.Add(ExploreSources.Bundled);
        return sources;
    }
}
