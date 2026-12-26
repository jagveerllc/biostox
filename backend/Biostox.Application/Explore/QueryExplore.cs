using Biostox.Application.Follows;
using Biostox.Application.Ingestion;
using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Follows;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>
/// A page of developments matching the filters, with the facets on the first page (no <see cref="Cursor"/>) and the
/// Sources freshness line. <see cref="Sort"/> is <c>newest</c> (<c>EventDate desc, Id asc</c>) or <c>best</c>, the
/// default with a search text: how well it matches, then newest. With a <see cref="Lens"/> (its
/// <see cref="ExploreTaxonomy"/> id) the page and the total are the lens's own records; the facets count every lens.
/// </summary>
public sealed record QueryExplore(string Sub, string Slug, ExploreFilters Filters, string? Cursor = null, int Limit = QueryExplore.DefaultLimit,
    string? Lens = null, string? Sort = null) : IRequest<ExploreResult>
{
    public const string Best = "best";
    public static readonly IReadOnlyList<string> Sorts = [Best, "newest"];
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;
    public const int MaxClosest = 3;
}

public sealed class QueryExploreValidator : AbstractValidator<QueryExplore>
{
    public QueryExploreValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.Cursor).MaximumLength(400);
        RuleFor(q => q.Limit).InclusiveBetween(1, QueryExplore.MaxLimit);
        RuleFor(q => q.Lens).Must(ExploreTaxonomy.IsLens!).When(q => q.Lens is not null).WithMessage("Select an Explore lens.");
        RuleFor(q => q.Sort).Must(QueryExplore.Sorts.Contains!).When(q => q.Sort is not null).WithMessage("Sort by best or newest.");
    }
}

public sealed class QueryExploreHandler(WorkspaceAccess access, IExploreReader reader, IFollowStore names, ExploreFreshnessReader freshness,
    TimeProvider clock)
    : IRequestHandler<QueryExplore, ExploreResult>
{
    public async Task<ExploreResult> Handle(QueryExplore request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var criteria = await ExploreFilterRules.ResolveAsync(request.Filters, reader,
            DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), cancellationToken) with { Lens = request.Lens };
        var after = request.Cursor is null ? null : ExploreCursor.Parse(request.Cursor);
        var best = criteria.Query is not null && (request.Sort ?? QueryExplore.Best) == QueryExplore.Best;

        var page = await reader.PageAsync(criteria, best, after, request.Limit, cancellationToken);
        ExploreFacets? facets = null;
        int total;
        if (after is null)
        {
            var counts = await reader.CountsAsync(criteria, cancellationToken);
            (total, facets) = (counts.Total, counts.Facets);
        }
        else
        {
            total = after.Total;
        }
        var last = page.Items.LastOrDefault();
        var next = page.HasMore && last is not null ? new ExploreCursor(last.Date, last.Id, total, (after?.Offset ?? 0) + page.Items.Count).Encode() : null;
        var labels = await reader.SubjectLabelsAsync([.. new[] { criteria.Subject, criteria.With }.OfType<string>()], cancellationToken);
        var searched = (criteria.Terms ?? []).Select(t => t.Means).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        // Network counts every match, also where a lens has none of them.
        var nothing = facets?.Lenses[ExploreTaxonomy.Network] == 0;
        return new ExploreResult(total, page.Items, next, facets, await freshness.ReadAsync(cancellationToken))
        {
            SearchedNames = searched,
            ClosestNames = nothing && searched.Count == 0 && criteria.Query is { } text ? await ClosestAsync(text, cancellationToken) : [],
            SubjectLabel = criteria.Subject is { } subject ? labels[subject] : null,
            WithLabel = criteria.With is { } with ? labels[with] : null
        };
    }

    private async Task<IReadOnlyList<ExploreName>> ClosestAsync(string text, CancellationToken cancellationToken)
    {
        if (text.Length < FollowNames.MinSuggestedLength)
            return [];
        var closest = await names.ClosestAsync([text], QueryExplore.MaxClosest * 2, cancellationToken);
        return [.. closest[text].Where(c => c.Kind == FollowKind.Subject).Take(QueryExplore.MaxClosest).Select(c => new ExploreName(c.TargetId, c.Label))];
    }
}

/// <summary>
/// The Sources line (<c>freshness</c>) from the registry and the stored source states: the enabled
/// sources of developments (not the bundled collection, nor bio.tools, which feeds Catalogs).
/// </summary>
public sealed class ExploreFreshnessReader(IExploreSourceRegistry registry, IExploreReader reader)
{
    public async Task<ExploreFreshness> ReadAsync(CancellationToken cancellationToken)
    {
        var enabled = registry.Sources.Where(s => s.Enabled && s.Key != ExploreSources.Curated && s.Area == ExploreSources.ExploreArea)
            .Select(s => s.Key).ToHashSet();
        if (enabled.Count == 0)
            return new ExploreFreshness(null, 0, 0);
        var all = await reader.SourceStatesAsync(cancellationToken);
        var states = all.Where(s => enabled.Contains(s.Key)).ToList();
        var failing = states.Where(s => s.Failing).Select(s => s.Key).ToHashSet();
        // Count a failed trial sweep once under its parent, without letting a history page advance live freshness.
        if (enabled.Contains(ExploreSources.ClinicalTrials) && all.Any(s => s.Failing && s.Key is TrialSweeps.RefreshKey or TrialSweeps.HistoryKey))
            failing.Add(ExploreSources.ClinicalTrials);
        failing.UnionWith(new[] { ExploreSources.OpenFdaKey, ExploreSources.Nih, ExploreSources.Nsf }
            .Where(key => enabled.Contains(key) && all.Any(s => s.Failing && s.Key == ExploreSources.HistoryOf(key))));
        return new ExploreFreshness(states.Max(s => s.LastSuccessAt), enabled.Count, failing.Count);
    }
}
