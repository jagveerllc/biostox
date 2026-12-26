using System.Text;
using System.Text.RegularExpressions;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Catalogs;

/// <summary>
/// A page of Catalogs entries: in one catalog or all, matching a search and (within a catalog)
/// every selected tag; reviewed entries first, then registry entries, each in name order. The first page carries the
/// catalogs, tags and entry count.
/// </summary>
public sealed record QueryCatalogs(string Sub, string Slug, string? Catalog = null, string? Q = null,
    IReadOnlyList<string>? Tags = null, string? Cursor = null, int? Limit = null) : IRequest<CatalogPage>
{
    public const int MaxQueryLength = 200;
    public const int MaxTagFilters = 12;
}

public sealed class QueryCatalogsValidator : AbstractValidator<QueryCatalogs>
{
    public QueryCatalogsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Q).MaximumLength(QueryCatalogs.MaxQueryLength);
        RuleFor(q => q.Tags).Must(t => t is null || t.Count <= QueryCatalogs.MaxTagFilters)
            .WithMessage($"At most {QueryCatalogs.MaxTagFilters} tags.");
        RuleForEach(q => q.Tags).NotEmpty().MaximumLength(120).Must(t => CatalogSeed.Slug().IsMatch(t))
            .WithMessage("Tags are lowercase words joined by hyphens.");
    }
}

public sealed class QueryCatalogsHandler(CatalogAccess access, ICatalogStore store) : IRequestHandler<QueryCatalogs, CatalogPage>
{
    public async Task<CatalogPage> Handle(QueryCatalogs request, CancellationToken cancellationToken)
    {
        await access.RequireWorkspaceAsync(request.Sub, request.Slug, cancellationToken);
        var criteria = CatalogSearch.Criteria(request.Catalog, request.Q, request.Tags);
        var (total, page) = await store.PageAsync(criteria, request.Cursor, request.Limit, cancellationToken);
        var facets = request.Cursor is null ? await store.FacetsAsync(criteria, cancellationToken) : null;
        return new CatalogPage(facets?.Catalogs, facets?.Tags, facets?.Entries, facets?.UpdatedAt, page.Items, total, page.NextCursor);
    }
}

/// <summary>How a Catalogs search reads: each word matches the start of a word in an entry's name, organization,
/// tags or description, and the whole text may also appear anywhere in the name.</summary>
public static partial class CatalogSearch
{
    public const int MaxTerms = 8;

    public static CatalogCriteria Criteria(string? catalog, string? q, IReadOnlyList<string>? tags)
    {
        var selected = (tags ?? []).Select(CatalogTags.Current).Distinct(StringComparer.Ordinal).ToArray();
        if (!string.IsNullOrEmpty(catalog) && !CatalogDefinitions.IsCatalog(catalog))
            throw CatalogFilterException.For("catalog", $"There is no catalog '{catalog}'.");
        if (selected.Length > 0 && string.IsNullOrEmpty(catalog))
            throw CatalogFilterException.For("tags", "Tags filter within a catalog; choose one first.");
        var query = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
        return new CatalogCriteria(string.IsNullOrEmpty(catalog) ? null : catalog, query, selected);
    }

    /// <summary>The search's words, lowercased (letters and digits only), for a prefix full-text match.</summary>
    public static IReadOnlyList<string> Terms(string query) =>
        Word().Matches(query.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
            .Select(m => m.Value).Distinct(StringComparer.Ordinal).Take(MaxTerms).ToArray();

    /// <summary>The <c>to_tsquery</c> text for <paramref name="terms"/>: every word as a prefix, all required.</summary>
    public static string TsQuery(IReadOnlyList<string> terms) => string.Join(" & ", terms.Select(t => t + ":*"));

    /// <summary>An <c>ILIKE</c> pattern matching <paramref name="query"/> anywhere, with <c>\</c> as the escape.</summary>
    public static string NamePattern(string query) =>
        "%" + query.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();
}
