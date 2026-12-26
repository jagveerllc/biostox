using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;

namespace Biostox.Application.Follows;

/// <summary>What a saved view stores, who may change it, and how it is shown.</summary>
public static class SavedViewRules
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Explore's lenses as its URL names them: the Production lens is <c>production</c>.</summary>
    public static IReadOnlyList<string> Lenses { get; } =
        ExploreTaxonomy.Lenses.Select(l => l.Id == "bioprocess" ? "production" : l.Id).ToList();

    /// <summary>
    /// The query to store for <paramref name="lens"/> and <paramref name="filters"/>, validated like Explore's
    /// filters (400 <c>explore-filter</c>, also for an unknown lens). Subject and place persist across lenses.
    /// Text is trimmed and domains and kinds put in taxonomy order.
    /// </summary>
    public static async Task<SavedViewQuery> ResolveAsync(string? lens, ExploreFilters filters, IExploreReader reader, DateOnly today,
        CancellationToken cancellationToken)
    {
        lens ??= ExploreUrl.DefaultLens;
        if (!Lenses.Contains(lens))
            throw ExploreFilterException.For("lens", $"'{StoredText.Cut(lens, 60, ellipsis: true)}' isn't an Explore lens.");
        var criteria = await ExploreFilterRules.ResolveAsync(filters, reader, today, cancellationToken);
        var domains = ExploreTaxonomy.Domains.Select(d => d.Id).Where(criteria.Domains.Contains).ToList();
        return Query(lens, new ExploreFilters(criteria.Structure, criteria.Query, domains, criteria.Company, criteria.Subject, criteria.Place,
            filters.Since, criteria.KindList, criteria.Study, criteria.With));
    }

    public static string Serialize(SavedViewQuery query) => JsonSerializer.Serialize(query, Json);

    /// <summary>The stored query; one that can't be read opens Explore's default view.</summary>
    public static SavedViewQuery Parse(string json)
    {
        try
        {
            var query = JsonSerializer.Deserialize<SavedViewQuery>(json, Json);
            if (query is not null)
                return Query(query.Lens, query);
        }
        catch (JsonException)
        {
        }
        return Query(null, new ExploreFilters());
    }

    /// <summary>A view's query with every default filled in.</summary>
    private static SavedViewQuery Query(string? lens, ExploreFilters filters) => new(lens ?? ExploreUrl.DefaultLens)
    {
        Structure = filters.Structure,
        Q = filters.Q,
        Domains = filters.Domains ?? [],
        Company = filters.Company,
        Subject = filters.Subject,
        With = filters.With,
        Place = filters.Place,
        Since = filters.Since ?? ExploreFilterRules.DefaultSince,
        Kinds = filters.Kinds ?? [],
        Study = filters.Study ?? []
    };

    /// <summary>The creator while they may still edit content, or an Admin or Owner.</summary>
    public static bool CanEdit(WorkspaceCaller caller, SavedView view) =>
        caller.Role.Allows(WorkspacePermission.Manage)
        || (view.CreatedBy == caller.User.Id && caller.Role.Allows(WorkspacePermission.EditContent));

    /// <summary>403 unless <see cref="CanEdit"/>.</summary>
    public static void RequireEdit(WorkspaceCaller caller, SavedView view)
    {
        if (CanEdit(caller, view))
            return;
        throw new RuleException(403, caller.Role.Allows(WorkspacePermission.EditContent)
            ? "Only the view's creator, Admins and Owners can change a saved view."
            : "Viewers can't change content in this workspace.");
    }

    public static async Task<IReadOnlyList<SavedViewView>> ToViewsAsync(IWorkspaceStore people, WorkspaceCaller caller,
        IReadOnlyList<SavedView> views, CancellationToken cancellationToken)
    {
        var names = await people.NamesAsync(views.Select(v => v.CreatedBy), cancellationToken);
        return views.Select(v => new SavedViewView(v.Id, v.Name, Parse(v.Query),
            Person.Of(v.CreatedBy, names),
            v.CreatedAt, v.UpdatedAt, CanEdit(caller, v))).ToList();
    }
}
