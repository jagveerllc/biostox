using Biostox.Application.Common;

namespace Biostox.Application.Catalogs;

/// <summary>400 <c>catalog-filter</c>: an unknown catalog, tags without a catalog, or a bad cursor. <c>filter</c> says which.</summary>
public sealed class CatalogFilterException(string detail) : ProblemException("catalog-filter", 400, "Unknown filter value", detail)
{
    public static CatalogFilterException For(string filter, string detail) =>
        new(detail) { Extensions = new Dictionary<string, object?> { ["filter"] = filter } };
}

/// <summary>429 <c>suggestion-limit</c>: a person may suggest at most <c>limit</c> tools a day, across workspaces.</summary>
public sealed class SuggestionLimitException(int limit) : ProblemException("suggestion-limit", 429, "Suggestion limit reached",
    $"You can suggest up to {limit} tools a day. Try again tomorrow.")
{
    public static SuggestionLimitException Of(int limit) =>
        new(limit) { Extensions = new Dictionary<string, object?> { ["limit"] = limit } };
}

/// <summary>409 <c>suggestion-reviewed</c>: the suggestion was already approved or rejected.</summary>
public sealed class SuggestionReviewedException(string status) : ProblemException("suggestion-reviewed", 409, "Already reviewed",
    $"This suggestion was already {status}.");

/// <summary>
/// 409 <c>catalog-item-exists</c>: approving would list a tool Catalogs already has (same website or name).
/// <c>itemId</c> names the entry.
/// </summary>
public sealed class CatalogItemExistsException(string itemId) : ProblemException("catalog-item-exists", 409, "Already in Catalogs",
    "Catalogs already lists this tool.")
{
    public string ItemId { get; } = itemId;

    public static CatalogItemExistsException For(string itemId) =>
        new(itemId) { Extensions = new Dictionary<string, object?> { ["itemId"] = itemId } };
}
