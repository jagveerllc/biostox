using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>
/// Who studies what, and how far along: the filtered clinical studies counted by organization, treatment or condition
/// (<see cref="Rows"/>) and by phase, the most studied first. The filters' own subjects aren't rows, nor are subjects that say
/// nothing about a study, such as placebo.
/// </summary>
public sealed record QueryLandscape(string Sub, string Slug, ExploreFilters Filters, SubjectKind Rows = SubjectKind.Organization,
    int Limit = QueryLandscape.DefaultLimit) : IRequest<Landscape>
{
    public const int DefaultLimit = 25;
    public const int MaxLimit = 200;
    public static readonly IReadOnlyList<SubjectKind> RowKinds = [SubjectKind.Organization, SubjectKind.Intervention, SubjectKind.Condition];

    /// <summary>The filters, over clinical studies.</summary>
    internal static Task<ExploreCriteria> CriteriaAsync(ExploreFilters filters, IExploreReader reader, DateTimeOffset now, CancellationToken cancellationToken) =>
        ExploreFilterRules.ResolveAsync(filters with { Kinds = [nameof(DevelopmentKind.ClinicalStudy)] }, reader,
            DateOnly.FromDateTime(now.UtcDateTime), cancellationToken);
}

public sealed class QueryLandscapeValidator : AbstractValidator<QueryLandscape>
{
    public QueryLandscapeValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.Rows).Must(QueryLandscape.RowKinds.Contains).WithMessage("Use Organization, Intervention or Condition.");
        RuleFor(q => q.Limit).InclusiveBetween(1, QueryLandscape.MaxLimit);
    }
}

public sealed class QueryLandscapeHandler(WorkspaceAccess access, IExploreReader reader, TimeProvider clock) : IRequestHandler<QueryLandscape, Landscape>
{
    public async Task<Landscape> Handle(QueryLandscape request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var criteria = await QueryLandscape.CriteriaAsync(request.Filters, reader, clock.GetUtcNow(), cancellationToken);
        return await reader.LandscapeAsync(criteria, request.Rows, request.Limit, cancellationToken);
    }
}

/// <summary><see cref="Studies"/> counts each filtered study once, <see cref="Total"/> the rows there are.</summary>
public sealed record Landscape(int Studies, int Total, IReadOnlyList<LandscapeRow> Rows);

/// <summary>
/// A subject's studies. A study in two phases (<c>Phase1</c>, <c>Phase2</c>) counts in both; <see cref="NoPhase"/> are those without
/// one, such as of devices.
/// </summary>
public sealed record LandscapeRow(string Id, string Label, SubjectKind Kind, int Studies, IReadOnlyDictionary<string, int> Phases, int NoPhase);
