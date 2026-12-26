using System.Text.Json.Serialization;

namespace Biostox.Application.Explore.Seed;

/// <summary>
/// The bundled collection's schema-1 format (<c>catalog/discovery/collection.json</c>): a bounded, reviewed set of
/// records imported into the development store on first start.
/// </summary>
public sealed record DiscoveryDataset(string Id, string Revision, string Label, string AsOf, string Coverage)
{
    public string Kind { get; init; } = "Curated";
}

public sealed record DiscoveryStructure(string Id, string Lens, string Label,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ParentId,
    string ReferenceFeatureId, string Context, IReadOnlyList<string> PresetIds);
public sealed record DiscoverySource(string Url, string Title, string Publisher, string PublishedAt,
    string RetrievedAt, string ContentHash, string SnapshotPath, string License);
public sealed record DiscoveryEvidence(string Text, string Kind, string Locator);
public sealed record DiscoveryAssociation(string StructureId, string Role, string Context, string Explanation, string Locator);
public sealed record DiscoverySubject(string Id, string Label, string Kind, string Relation);
public sealed record DiscoveryGeography(string Label, double Latitude, double Longitude, string Role, string Context, string Locator);
public sealed record DiscoveryCompany(string Symbol, string Exchange, string Name, string Role, string SourceUrl, string Locator);
public sealed record DiscoveryItem(string Id, string Kind, string Title, string Date, string Summary,
    IReadOnlyList<string> Domains, DiscoverySource Source, DiscoveryEvidence Evidence,
    IReadOnlyList<DiscoveryAssociation> Associations, IReadOnlyList<DiscoverySubject> Subjects,
    IReadOnlyList<DiscoveryGeography> Geography, IReadOnlyList<DiscoveryCompany>? PublicCompanies = null);
public sealed record DiscoveryCollection(int SchemaVersion, DiscoveryDataset Dataset,
    IReadOnlyList<DiscoveryStructure> Structures, IReadOnlyList<DiscoveryItem> Items);
