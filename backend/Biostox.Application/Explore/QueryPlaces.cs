using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>The globe's clusters for the filtered set: at most <see cref="MaxCells"/> cells, the fullest first.</summary>
public sealed record QueryPlaces(string Sub, string Slug, ExploreFilters Filters) : IRequest<ExplorePlacesResult>
{
    public const int MaxCells = 5000;
}

public sealed class QueryPlacesValidator : AbstractValidator<QueryPlaces>
{
    public QueryPlacesValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
    }
}

public sealed class QueryPlacesHandler(WorkspaceAccess access, IExploreReader reader, TimeProvider clock)
    : IRequestHandler<QueryPlaces, ExplorePlacesResult>
{
    public async Task<ExplorePlacesResult> Handle(QueryPlaces request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var criteria = await ExploreFilterRules.ResolveAsync(request.Filters, reader,
            DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), cancellationToken);
        return await reader.PlacesAsync(criteria, QueryPlaces.MaxCells, cancellationToken);
    }
}

/// <summary>
/// The places inside one globe cell, with how many filtered developments each has, so a selected cluster can set
/// the <c>place</c> filter. The filters are optional.
/// </summary>
public sealed record GetPlaceCell(string Sub, string Slug, string CellKey, ExploreFilters Filters) : IRequest<IReadOnlyList<ExplorePlace>>;

public sealed class GetPlaceCellValidator : AbstractValidator<GetPlaceCell>
{
    public GetPlaceCellValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.CellKey).NotEmpty().Matches(ExploreFilterRules.CellKey())
            .WithMessage("Use a cell key as Explore returns it (latitude,longitude to 1 decimal place).");
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
    }
}

public sealed class GetPlaceCellHandler(WorkspaceAccess access, IExploreReader reader, TimeProvider clock)
    : IRequestHandler<GetPlaceCell, IReadOnlyList<ExplorePlace>>
{
    public async Task<IReadOnlyList<ExplorePlace>> Handle(GetPlaceCell request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var criteria = await ExploreFilterRules.ResolveAsync(request.Filters, reader,
            DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), cancellationToken);
        return await reader.CellAsync(criteria, request.CellKey, cancellationToken);
    }
}
