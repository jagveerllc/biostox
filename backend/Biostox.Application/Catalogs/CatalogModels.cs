namespace Biostox.Application.Catalogs;

public sealed record CatalogDefinition(string Id, string Name, string Description);
public sealed record CatalogMembership(string CatalogId, IReadOnlyList<string> Tags);
public sealed record CatalogSource(string Title, string Url, string AccessedOn);

/// <summary>An entry as the bundled seed files describe it.</summary>
public sealed record CatalogItem(string Id, string Name, string Description, string Website,
    string? Organization, string? License, IReadOnlyList<CatalogMembership> Memberships,
    IReadOnlyList<CatalogSource> Sources);

/// <summary>
/// The six catalogs. They are code: entries reference them by id, and the bundled directory must list the same
/// ones.
/// </summary>
public static class CatalogDefinitions
{
    public static readonly IReadOnlyList<CatalogDefinition> All =
    [
        new("ml-models", "ML Models", "Models for predicting, understanding and designing biological systems."),
        new("open-source-software", "Open Source Software", "Open tools for biological analysis, laboratory workflows and research."),
        new("commercial-software", "Commercial Software", "Platforms for research, design, analysis and laboratory operations."),
        new("instruments", "Instruments", "Equipment for sequencing, imaging, automation and bioprocessing."),
        new("companies", "Companies", "Organizations building biotechnology across health, industry and the environment."),
        new("datasets", "Datasets", "Reference data and research collections for biology and machine learning.")
    ];

    public static bool IsCatalog(string? id) => id is not null && All.Any(c => c.Id == id);
}
