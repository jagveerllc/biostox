using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore;

/// <summary>Explore's address in the SPA.</summary>
public static class ExploreUrl
{
    public const string DefaultLens = "body";

    /// <summary>
    /// The path for a lens (as the URL names it) and filters, as the SPA writes it: the default lens and window left out.
    /// </summary>
    public static string Path(string slug, string? lens, ExploreFilters filters)
    {
        var query = string.Join('&', new (string Name, string? Value)[]
            {
                ("lens", lens == DefaultLens ? null : lens),
                ("structure", filters.Structure),
                ("q", filters.Q),
                ("domains", List(filters.Domains)),
                ("kinds", List(filters.Kinds)),
                ("study", List(filters.Study)),
                ("company", filters.Company),
                ("subject", filters.Subject),
                ("with", filters.With),
                ("place", filters.Place),
                ("since", filters.Since == ExploreFilterRules.DefaultSince ? null : filters.Since)
            }
            .Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!)}"));
        return $"/w/{Uri.EscapeDataString(slug)}/explore" + (query.Length == 0 ? "" : "?" + query);
    }

    private static string? List(IReadOnlyList<string>? values) => values is null ? null : string.Join(',', values);
}
