using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>Current public records grouped by their event date, never by ingestion time or result page.</summary>
public sealed record QueryExploreMetrics(string Sub, string Slug, string Lens, ExploreFilters Filters) : IRequest<MetricSeries>
{
    public const int MaxPeriods = 12;
    public const string Domains = "domains";
}

public sealed class QueryExploreMetricsValidator : AbstractValidator<QueryExploreMetrics>
{
    public QueryExploreMetricsValidator()
    {
        RuleFor(x => x.Sub).NotEmpty();
        RuleFor(x => x.Slug).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Lens).Must(id => id == QueryExploreMetrics.Domains ||
            ExploreTaxonomy.IsLens(id))
            .WithMessage("Select an Explore lens.");
        RuleFor(x => x.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
    }
}

public sealed class QueryExploreMetricsHandler(WorkspaceAccess access, IExploreReader reader, IExploreMetricsReader metrics, TimeProvider clock)
    : IRequestHandler<QueryExploreMetrics, MetricSeries>
{
    public async Task<MetricSeries> Handle(QueryExploreMetrics request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var criteria = await ExploreFilterRules.ResolveAsync(request.Filters, reader, today, cancellationToken);
        return await metrics.ReadAsync(criteria, request.Lens, today, cancellationToken);
    }
}

public interface IExploreMetricsReader
{
    Task<MetricSeries> ReadAsync(ExploreCriteria criteria, string lens, DateOnly today, CancellationToken cancellationToken);
}

/// <summary>Full and every period are independent aggregates. Keys can overlap. Summary counts each matching record once.</summary>
public sealed record MetricSeries(MetricFrame? Full, IReadOnlyList<MetricFrame> Periods, bool Truncated);
public sealed record MetricFrame(DateOnly From, DateOnly Through, MetricSample Summary, IReadOnlyList<MetricSample> Values);

/// <summary>
/// Linked counts developments linked to at least one issuer. Companies counts distinct symbols.
/// NIH award amounts and NSF estimated totals are separate. No reported amount yields null, never zero.
/// Prior and Recent compare the first and last equal numbers of days in the selected window.
/// </summary>
public class MetricSample
{
    public string Key { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }
    public int Activity { get; init; }
    public int Linked { get; init; }
    public int Companies { get; init; }
    public int Awards { get; init; }
    public int NihAwards { get; init; }
    public int NsfAwards { get; init; }
    public int NihReported { get; init; }
    public int NsfReported { get; init; }
    public decimal? NihUsd { get; init; }
    public decimal? NsfUsd { get; init; }
    public int Recent { get; init; }
    public int Prior { get; init; }
}
