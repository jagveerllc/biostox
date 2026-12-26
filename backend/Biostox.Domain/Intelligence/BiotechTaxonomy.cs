namespace Biostox.Domain.Intelligence;

public sealed record BiotechDomain(int Version, string Id, string Name);

/// <summary>
/// Versioned navigation vocabulary. Application domains overlap; these are not exclusive industry silos.
/// New releases retain old versions so persisted classifications keep their original meaning.
/// </summary>
public static class BiotechTaxonomy
{
    public const int Version = 1;

    public static IReadOnlyList<BiotechDomain> Domains { get; } = Array.AsReadOnly<BiotechDomain>(
    [
        new(Version, "biopharma", "Biopharma"),
        new(Version, "diagnostics", "Diagnostics"),
        new(Version, "synbio", "Synthetic and engineering biology"),
        new(Version, "industrial", "Industrial biotechnology"),
        new(Version, "food", "Food and cellular agriculture"),
        new(Version, "agriculture", "Agricultural and animal biotechnology"),
        new(Version, "environment", "Environmental biotechnology"),
        new(Version, "tools", "Tools and infrastructure")
    ]);

    public static bool HasDomain(string id, int version = Version) =>
        Domains.Any(d => d.Version == version && d.Id == id);
}
