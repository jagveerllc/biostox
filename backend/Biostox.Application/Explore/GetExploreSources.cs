using Biostox.Application.Workspaces;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Ingestion;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>Every known source with its last sync, counts, schedule and terms (the Sources drawer).</summary>
public sealed record GetExploreSources(string Sub, string Slug) : IRequest<IReadOnlyList<ExploreSourceStatus>>;

public sealed class GetExploreSourcesValidator : AbstractValidator<GetExploreSources>
{
    public GetExploreSourcesValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
    }
}

/// <summary>
/// The bundled collection counts all its records (437), though most carry the key of the source they were captured
/// from, and none of them as new.
/// </summary>
public sealed class GetExploreSourcesHandler(WorkspaceAccess access, IExploreSourceRegistry registry, IExploreReader reader, SeedCollection seed,
    TimeProvider clock) : IRequestHandler<GetExploreSources, IReadOnlyList<ExploreSourceStatus>>
{
    public async Task<IReadOnlyList<ExploreSourceStatus>> Handle(GetExploreSources request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var activity = (await reader.SourcesAsync(clock.GetUtcNow().AddDays(-1), cancellationToken)).ToDictionary(a => a.Key);
        return registry.Sources.Select(source =>
        {
            var a = activity.GetValueOrDefault(source.Key);
            var state = a?.State;
            var error = state?.Failing == true ? state.Error : null;
            var bundled = source.Key == ExploreSources.Curated;
            return new ExploreSourceStatus(source.Key, source.Label, source.Publisher, source.Area, source.Enabled, state?.LastSuccessAt,
                state?.LastAttemptAt, error?.Message, error?.Code, bundled ? seed.Items.Count : a?.ItemCount ?? 0,
                bundled ? 0 : a?.NewLast24h ?? 0, source.Enabled ? state?.NextRunAt : null, source.Terms)
            {
                TrialCoverage = source.Enabled && source.Key == ExploreSources.ClinicalTrials ? TrialSweeps.Coverage(activity) : null
            };
        }).ToList();
    }
}
