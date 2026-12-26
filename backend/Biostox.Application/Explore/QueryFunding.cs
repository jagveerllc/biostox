using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>What <see cref="QueryFunding"/> puts first.</summary>
public enum FundingSort { Awards, Nih, Nsf }

/// <summary>
/// Who is funded for a topic, where, and with how much: the filtered research awards by the organization that got them.
/// </summary>
public sealed record QueryFunding(string Sub, string Slug, ExploreFilters Filters, FundingSort Sort = FundingSort.Awards,
    int Limit = QueryFunding.DefaultLimit) : IRequest<Funding>
{
    public const int DefaultLimit = 25;
    public const int MaxLimit = 200;

    /// <summary>The filters, over research awards.</summary>
    internal static Task<ExploreCriteria> CriteriaAsync(ExploreFilters filters, IExploreReader reader, DateTimeOffset now, CancellationToken cancellationToken) =>
        ExploreFilterRules.ResolveAsync(filters with { Kinds = [nameof(DevelopmentKind.ResearchAward)] }, reader,
            DateOnly.FromDateTime(now.UtcDateTime), cancellationToken);
}

public sealed class QueryFundingValidator : AbstractValidator<QueryFunding>
{
    public QueryFundingValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.Sort).IsInEnum();
        RuleFor(q => q.Limit).InclusiveBetween(1, QueryFunding.MaxLimit);
    }
}

public sealed class QueryFundingHandler(WorkspaceAccess access, IExploreReader reader, TimeProvider clock) : IRequestHandler<QueryFunding, Funding>
{
    public async Task<Funding> Handle(QueryFunding request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var criteria = await QueryFunding.CriteriaAsync(request.Filters, reader, clock.GetUtcNow(), cancellationToken);
        return await reader.FundingAsync(criteria, request.Sort, request.Limit, cancellationToken);
    }
}

/// <summary>
/// <see cref="Awards"/> counts each filtered award once, <see cref="Total"/> the organizations. <see cref="From"/> and
/// <see cref="Through"/> are the first and last award's dates.
/// </summary>
public sealed record Funding(int Awards, int Total, FundingAmount Nih, FundingAmount Nsf, DateOnly? From, DateOnly? Through, IReadOnlyList<FundingRow> Rows);

/// <param name="Place">The city that most of its awards here name, if any does.</param>
public sealed record FundingRow(string Id, string Label, string? Place, int Awards, FundingAmount Nih, FundingAmount Nsf, DateOnly Latest);

/// <summary>
/// One agency's awards. NIH gives what it awarded for one year and NSF its estimate for the whole award, so the two are never
/// added up. <see cref="Reported"/> of the awards have an amount. Without any, <see cref="Usd"/> is null, never zero.
/// </summary>
public sealed record FundingAmount(int Awards, int Reported, decimal? Usd);
