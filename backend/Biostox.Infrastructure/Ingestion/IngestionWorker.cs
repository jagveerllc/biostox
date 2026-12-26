using Biostox.Application.Catalogs;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Application.Programs;
using Biostox.Infrastructure.Intelligence;
using Jagveer.Platform.Runtime.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// The enabled sources (<c>Ingestion:*</c>) with their schedules. SEC filings run only when the operator has named
/// itself (<c>Ingestion:Sources:Sec:UserAgent</c>) and the issuer list (<paramref name="filers"/>) is there, the decision
/// dates in them when what is stored about those companies (<paramref name="decisions"/>) is too; PubMed when the stored
/// studies (<paramref name="studies"/>) are.
/// </summary>
public sealed class IngestionSources(IOptions<IngestionOptions> options, SourceClient http, TimeProvider clock, IGazetteer gazetteer,
    BioToolsVocabulary vocabulary, IFilerDirectory? filers = null, IStudyDirectory? studies = null, IDecisionDirectory? decisions = null)
{
    /// <summary>Sources run at once, so that a long backfill holds one slot and the feeds keep their schedule.</summary>
    public const int Concurrency = 3;

    /// <summary>Pages one run fetches at most. A run that stops before its source is caught up goes on at the next poll.</summary>
    public const int MaxPagesPerRun = 50;

    /// <summary>A run fetches no further page after this long, so one slow source can't hold a slot.</summary>
    public static readonly TimeSpan MaxRunTime = TimeSpan.FromMinutes(3);

    public IReadOnlyList<IngestionSource> Enabled()
    {
        var settings = options.Value;
        var sources = new List<IngestionSource>();
        if (!settings.Enabled)
            return sources;
        var s = settings.Sources;
        if (s.ClinicalTrials.Enabled)
            Add(new ClinicalTrialsAdapter(http, options, clock), ClinicalTrialsAdapter.Interval);
        if (s.ClinicalTrials.Enabled && studies is ITrialDirectory trials)
        {
            sources.Add(new(new TrialRefreshAdapter(http, options, clock, trials, ProgramRegistry.StudyIds), TrialRefreshAdapter.Interval,
                TrialRefreshAdapter.BatchesPerRun, MaxRunTime, Paced: true));
            Add(new TrialHistoryAdapter(http, options, clock, trials), TrialHistoryAdapter.Interval);
        }
        if (s.NihReporter.Enabled)
            Awards(new NihReporterAdapter(http, options, clock, gazetteer), NihReporterAdapter.Interval);
        if (s.Nsf.Enabled)
            Awards(new NsfAwardsAdapter(http, options, clock, gazetteer), NsfAwardsAdapter.Interval);
        if (s.BioTools.Enabled)
            Add(new BioToolsAdapter(http, options, vocabulary, clock), BioToolsAdapter.Interval);
        if (s.OpenFda.Enabled)
        {
            Add(new OpenFdaAdapter(http, options, clock, gazetteer), OpenFdaAdapter.Interval);
            Add(new OpenFdaHistoryAdapter(http, options, clock, gazetteer), OpenFdaHistoryAdapter.Interval);
        }
        if (s.BioRxiv.Enabled)
            Add(new PreprintAdapter(ExploreSources.BioRxivKey, http, options, clock), PreprintAdapter.Interval);
        if (s.MedRxiv.Enabled)
            Add(new PreprintAdapter(ExploreSources.MedRxivKey, http, options, clock), PreprintAdapter.Interval);
        if (s.Sec.Active && filers is not null)
            Add(new SecFilingsAdapter(http, options, clock, filers), SecFilingsAdapter.Interval);
        if (s.Sec.Active && filers is not null && decisions is not null)
            Add(new DecisionDatesAdapter(http, options, clock, filers, decisions), SecFilingsAdapter.Interval);
        if (s.FdaMeetings.Enabled)
            Add(new FdaMeetingsAdapter(http, options, clock), FdaMeetingsAdapter.Interval, pages: 1);
        if (s.PubMed.Enabled && studies is not null)
            Add(new PubMedAdapter(http, options, clock, studies), PubMedAdapter.Interval);
        foreach (var (id, feed) in settings.Feeds.Where(f => f.Value.Enabled).OrderBy(f => f.Key, StringComparer.Ordinal))
            Add(new FeedAdapter(id.ToLowerInvariant(), feed, http, clock), FeedAdapter.Interval, pages: 1);
        return sources;

        void Add(ISourceAdapter adapter, TimeSpan interval, int pages = MaxPagesPerRun) =>
            sources.Add(new(adapter, interval, pages, MaxRunTime));

        void Awards(IAwardSource awards, TimeSpan interval)
        {
            Add(awards, interval);
            Add(new AwardHistoryAdapter(awards, clock), AwardHistoryAdapter.Interval);
        }
    }
}

/// <summary>
/// The one scheduler, in the <c>worker</c> and <c>all</c> roles: every <see cref="Poll"/> it runs the
/// due sources, up to <see cref="IngestionSources.Concurrency"/> at once (each in its own scope, so one source's
/// failure never reaches another; each run stops at its page and time budgets), then reclassifies stored rule links
/// still on an older revision, then every <see cref="JoinInterval"/> joins the names of one drug or condition, then asks
/// AI what <c>Ingestion:Ai</c> turns on: what unknown names mean, and a few developments' enrichment. A provider
/// failure pauses both for <see cref="AiPause"/>; it never delays the sources.
/// </summary>
public sealed class IngestionWorker(IServiceScopeFactory scopes, IngestionSources sources, TimeProvider clock, ILogger<IngestionWorker> logger)
    : BackgroundService
{
    public static readonly TimeSpan Poll = TimeSpan.FromSeconds(30);
    public const int ReclassifyBatch = 500;
    public const int EnrichBatch = 5;
    public static readonly TimeSpan AiPause = TimeSpan.FromMinutes(15);

    /// <summary>How often names are joined, and looked for once the model was asked about all of them. The first time is when the worker starts.</summary>
    public static readonly TimeSpan JoinInterval = TimeSpan.FromHours(1);

    private readonly FailedTries _tries = new(clock, logger);
    private readonly string _owner = Owner();
    private DateTimeOffset _aiPausedUntil = DateTimeOffset.MinValue;
    private DateTimeOffset _joinNamesAt = DateTimeOffset.MinValue;
    private DateTimeOffset _suggestNamesAt = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var enabled = sources.Enabled();
        logger.LogInformation("Ingestion: {Count} sources ({Keys})", enabled.Count, string.Join(", ", enabled.Select(s => s.Adapter.Key)));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(enabled, stoppingToken);
                _tries.Worked("read the sources");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                _tries.Failed("read the sources", e);
            }

            try
            {
                await Task.Delay(Poll, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>
    /// The order a poll starts the sources in: fewest pages a run first (the feeds take one page each), then as
    /// configured, so on a first start the hourly feeds don't queue behind the backfills.
    /// </summary>
    internal static IEnumerable<IngestionSource> RunOrder(IEnumerable<IngestionSource> enabled) => enabled.OrderBy(s => s.MaxPagesPerRun);

    /// <summary>One poll: each due source, then reclassification, joined names and AI enrichment.</summary>
    public async Task TickAsync(IReadOnlyList<IngestionSource> enabled, CancellationToken cancellationToken)
    {
        await using (var scope = scopes.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<SourceLeases>().EnsureAsync(enabled.Select(s => s.Adapter.Key), cancellationToken);

        // A few at a time, the quickest first: a slow source holds one slot, never the others.
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = IngestionSources.Concurrency, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(RunOrder(enabled), parallel, async (source, ct) =>
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IngestionRunner>().RunAsync(source, _owner, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogError(e, "Ingestion {Source} could not record its run", source.Adapter.Key);
            }
        });

        // Batch after batch for as long as a poll, so a new revision reaches a whole store within minutes.
        var (reclassified, batch, until) = (0, 0, clock.GetUtcNow() + Poll);
        do
        {
            await using var scope = scopes.CreateAsyncScope();
            batch = await scope.ServiceProvider.GetRequiredService<Reclassifier>().RunBatchAsync(ReclassifyBatch, cancellationToken);
            reclassified += batch;
        } while (batch > 0 && clock.GetUtcNow() < until);
        if (reclassified > 0)
            logger.LogInformation("Reclassified {Count} developments to rule revision {Revision}", reclassified, DevelopmentRules.Revision);

        if (clock.GetUtcNow() >= _joinNamesAt)
        {
            _joinNamesAt = clock.GetUtcNow() + JoinInterval;
            await using var scope = scopes.CreateAsyncScope();
            var joined = await scope.ServiceProvider.GetRequiredService<SubjectNameJoiner>().RunAsync(cancellationToken);
            if (joined != new SubjectJoinResult(0, 0, 0))
                logger.LogInformation("Joined names: {Names} known names, {Subjects} drugs and conditions and {Links} links of records changed",
                    joined.Names, joined.Subjects, joined.Links);
        }

        if (clock.GetUtcNow() >= _aiPausedUntil)
            await SuggestNamesAsync(cancellationToken);
        if (clock.GetUtcNow() >= _aiPausedUntil)
            await EnrichAsync(cancellationToken);
    }

    private async Task SuggestNamesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (clock.GetUtcNow() < _suggestNamesAt || scope.ServiceProvider.GetService<SubjectNameSuggester>() is not { } suggester)
            return;
        var pass = await suggester.RunAsync(cancellationToken);
        if (pass.ProviderFailed)
            _aiPausedUntil = clock.GetUtcNow() + AiPause;
        else if (pass.Asked == 0)
            _suggestNamesAt = clock.GetUtcNow() + JoinInterval;
        else
            logger.LogInformation("AI names: {Suggested} of {Asked} names may mean a known drug or condition; curators decide", pass.Suggested, pass.Asked);
    }

    private async Task EnrichAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (scope.ServiceProvider.GetService<DevelopmentEnricher>() is not { } enricher)
            return;
        var pass = await enricher.RunAsync(EnrichBatch, cancellationToken);
        if (pass.ProviderFailed)
            _aiPausedUntil = clock.GetUtcNow() + AiPause;
        if (pass.Attempted > 0)
            logger.LogInformation("AI enrichment: {Enriched} of {Attempted} developments enriched{Budget}", pass.Enriched, pass.Attempted,
                pass.BudgetSpent ? "; today's token budget is spent" : "");
    }

    private static string Owner()
    {
        var owner = $"{Environment.MachineName}:{Environment.ProcessId}:{Guid.NewGuid():N}";
        return owner.Length <= Biostox.Domain.Intelligence.SourceState.MaxLeaseOwnerLength ? owner : owner[^Biostox.Domain.Intelligence.SourceState.MaxLeaseOwnerLength..];
    }
}
