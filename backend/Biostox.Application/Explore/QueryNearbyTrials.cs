using System.Globalization;
using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>
/// The filtered studies that recruit within <see cref="Within"/> kilometers of the filters' place, the nearest first. A location
/// that the registry says isn't recruiting doesn't count, and neither does a study that people join only when invited.
/// </summary>
public sealed record QueryNearbyTrials(string Sub, string Slug, ExploreFilters Filters, int Within = QueryNearbyTrials.DefaultWithin,
    int Limit = QueryNearbyTrials.DefaultLimit) : IRequest<NearbyTrials>
{
    public const int DefaultWithin = 50;
    public const int MaxWithin = 500;
    public const int DefaultLimit = 25;
    public const int MaxLimit = 100;
}

public sealed class QueryNearbyTrialsValidator : AbstractValidator<QueryNearbyTrials>
{
    public QueryNearbyTrialsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.Filters.Place).NotEmpty().When(q => q.Filters is not null).WithMessage("Choose a place.");
        RuleFor(q => q.Within).InclusiveBetween(1, QueryNearbyTrials.MaxWithin);
        RuleFor(q => q.Limit).InclusiveBetween(1, QueryNearbyTrials.MaxLimit);
    }
}

public sealed class QueryNearbyTrialsHandler(WorkspaceAccess access, IExploreReader reader, INearbyReader nearby, TimeProvider clock)
    : IRequestHandler<QueryNearbyTrials, NearbyTrials>
{
    public async Task<NearbyTrials> Handle(QueryNearbyTrials request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var filters = request.Filters with
        {
            Since = null, Kinds = [nameof(DevelopmentKind.ClinicalStudy)],
            Study = [.. (request.Filters.Study ?? []).Where(f => !StudyFilters.IsStatus(f)), StudyFilters.Recruiting]
        };
        var criteria = await ExploreFilterRules.ResolveAsync(filters, reader, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), cancellationToken);
        var center = request.Filters.Place!.Split(',').Select(part => double.Parse(part, CultureInfo.InvariantCulture)).ToArray();
        var (total, items) = await nearby.TrialsAsync(criteria with { Place = null }, center[0], center[1], request.Within, request.Limit, cancellationToken);
        var subjects = await reader.SubjectLabelsAsync([.. new[] { criteria.Subject, criteria.With }.OfType<string>()], cancellationToken);
        return new NearbyTrials(new StudyPlace(request.Filters.Place, await nearby.LabelAsync(request.Filters.Place, cancellationToken)),
            request.Within, total, items, [.. subjects.Values]);
    }
}

/// <summary>The places where studies run whose name begins with <paramref name="Search"/>, those with the most studies first.</summary>
public sealed record SearchStudyPlaces(string Sub, string Slug, string Search) : IRequest<IReadOnlyList<StudyPlace>>
{
    public const int Limit = 8;
}

public sealed class SearchStudyPlacesValidator : AbstractValidator<SearchStudyPlaces>
{
    public SearchStudyPlacesValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Search).NotEmpty().MaximumLength(100);
    }
}

public sealed class SearchStudyPlacesHandler(WorkspaceAccess access, INearbyReader nearby) : IRequestHandler<SearchStudyPlaces, IReadOnlyList<StudyPlace>>
{
    public async Task<IReadOnlyList<StudyPlace>> Handle(SearchStudyPlaces request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var text = request.Search.Trim();
        var found = await nearby.PlacesAsync(text, SearchStudyPlaces.Limit, cancellationToken);
        // "New York, NY": the registry writes states out.
        return found.Count == 0 && text.IndexOf(',') is > 0 and var comma
            ? await nearby.PlacesAsync(text[..(comma + 1)], SearchStudyPlaces.Limit, cancellationToken)
            : found;
    }
}

public interface INearbyReader
{
    Task<(int Total, IReadOnlyList<NearbyTrial> Items)> TrialsAsync(ExploreCriteria criteria, double latitude, double longitude, int within, int take,
        CancellationToken cancellationToken);

    /// <summary>The places of studies whose label begins with <paramref name="prefix"/>, whatever its case and accents.</summary>
    Task<IReadOnlyList<StudyPlace>> PlacesAsync(string prefix, int take, CancellationToken cancellationToken);

    Task<string> LabelAsync(string placeKey, CancellationToken cancellationToken);
}

/// <param name="Key">The value of the <c>place</c> filter.</param>
/// <param name="Label">City, state and country, as the registry writes them.</param>
public sealed record StudyPlace(string Key, string Label);

/// <param name="Subjects">The names of the filters' subjects.</param>
public sealed record NearbyTrials(StudyPlace Place, int Within, int Total, IReadOnlyList<NearbyTrial> Items, IReadOnlyList<string> Subjects);

/// <param name="Nearest">The label of the nearest location that recruits, <paramref name="Kilometers"/> away.</param>
/// <param name="Places">How many cities or points within the distance have a location that recruits.</param>
/// <param name="Updated">The day of the registry entry's last update.</param>
public sealed record NearbyTrial(string Id, string Title, string? Sponsor, IReadOnlyList<string> Phases, string? Sex, string? MinimumAge,
    string? MaximumAge, bool? HealthyVolunteers, string? Updated, string Url, string Nearest, int Kilometers, int Places);
