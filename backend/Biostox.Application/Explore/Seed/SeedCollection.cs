using System.Globalization;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore.Seed;

/// <summary>
/// The collection bundled with this application (<c>catalog/discovery/</c>), validated before anything is imported:
/// the exact collection bytes must match the review policy's pin, and every record's retained source extraction must
/// match its reviewed hash. Its structures must be <see cref="ExploreTaxonomy"/>'s. No network call occurs.
/// </summary>
public sealed class SeedCollection
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly HashSet<string> Lenses = [.. ExploreTaxonomy.StructureLenses];
    private readonly DiscoveryCollection _collection;
    private readonly Dictionary<string, JsonObject> _facts = new(StringComparer.Ordinal);

    public SeedCollection() : this(ReadCollectionBytes(), ReadSnapshot, ReadPolicy()) { }

    internal SeedCollection(DiscoveryCollection collection, Func<string, byte[]> readSnapshot, DiscoveryPolicy policy)
        : this(JsonSerializer.SerializeToUtf8Bytes(collection, Json), readSnapshot, policy) { }

    internal SeedCollection(byte[] collectionBytes, Func<string, byte[]> readSnapshot, DiscoveryPolicy policy)
    {
        // The reviewed package pin covers the actual returned claims, including associations and
        // coordinates. Checking only snapshot hashes would permit collection-only edits to bypass review.
        Require(policy is not null && Regex.IsMatch(policy.CollectionHash ?? "", "^[a-fA-F0-9]{64}$"),
            "Discovery collection review hash is missing or invalid.");
        Require(string.Equals(Convert.ToHexString(SHA256.HashData(collectionBytes)), policy.CollectionHash,
            StringComparison.OrdinalIgnoreCase), "Discovery collection review hash mismatch.");
        var collection = JsonSerializer.Deserialize<DiscoveryCollection>(collectionBytes, Json)
            ?? throw new InvalidOperationException("The curated discovery collection is invalid.");
        Validate(collection, Read, policy);
        _collection = collection;

        byte[] Read(string path)
        {
            var bytes = readSnapshot(path);
            if (bytes is { Length: > 0 and <= 1_000_000 } && FactsOf(bytes) is { } facts)
                _facts[path] = facts;
            return bytes;
        }
    }

    public DiscoveryDataset Dataset => _collection.Dataset;

    public IReadOnlyList<DiscoveryStructure> Structures => _collection.Structures;

    public IReadOnlyList<DiscoveryItem> Items => _collection.Items;

    /// <summary>The <c>facts</c> object of the item's retained source extraction (studies and awards), or null.</summary>
    public JsonObject? SnapshotFacts(DiscoveryItem item) =>
        _facts.TryGetValue(item.Source.SnapshotPath, out var facts) ? (JsonObject)facts.DeepClone() : null;

    private static JsonObject? FactsOf(byte[] snapshot)
    {
        try
        {
            return JsonNode.Parse(snapshot) is JsonObject { } root && root["facts"] is JsonObject facts ? facts : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static byte[] ReadCollectionBytes()
    {
        using var stream = typeof(SeedCollection).Assembly.GetManifestResourceStream("Biostox.Explore.Seed.collection.json")
            ?? throw new InvalidOperationException("The curated discovery collection is missing.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static byte[] ReadSnapshot(string path)
    {
        using var stream = typeof(SeedCollection).Assembly.GetManifestResourceStream("Biostox.Explore.Seed." + path)
            ?? throw new InvalidOperationException("A curated discovery source snapshot is missing.");
        if (stream.Length > 1_000_000) throw new InvalidOperationException("Discovery source snapshot exceeds its bound.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static DiscoveryPolicy ReadPolicy()
    {
        using var stream = typeof(SeedCollection).Assembly.GetManifestResourceStream("Biostox.Explore.Seed.policy.json")
            ?? throw new InvalidOperationException("The curated discovery review policy is missing.");
        return JsonSerializer.Deserialize<DiscoveryPolicy>(stream, Json)
            ?? throw new InvalidOperationException("The curated discovery review policy is invalid.");
    }

    internal static void Validate(DiscoveryCollection c, Func<string, byte[]> readSnapshot, DiscoveryPolicy policy)
    {
        Require(c is not null && c.SchemaVersion == 1, "A version 1 discovery collection is required.");
        Require(c!.Dataset is not null && ValidId(c.Dataset.Id) && Text(c.Dataset.Revision, 200)
            && Text(c.Dataset.Label, 500) && Text(c.Dataset.Coverage, 2000) && Date(c.Dataset.AsOf), "Invalid discovery dataset provenance.");
        Require(policy is not null && policy.SchemaVersion == 1 && policy.DatasetId == c.Dataset.Id
            && policy.Revision == c.Dataset.Revision && Date(policy.ReviewedOn) && Text(policy.Scope, 4000)
            && policy.Sources is { Count: > 0 and <= 1000 }, "Invalid discovery review policy.");
        Require(policy.Sources.All(p => p is not null && Https(p.Url)
            && Regex.IsMatch(p.ContentHash ?? "", "^[a-fA-F0-9]{64}$") && Text(p.ReviewBasis, 4000)
            && p.Retention && p.Display && p.CommercialUse), "Discovery source review does not permit this package.");
        Require(policy.Sources.Select(p => (p.Url, p.ContentHash.ToLowerInvariant())).Distinct().Count() == policy.Sources.Count,
            "Duplicate discovery source review.");
        var reviewed = policy.Sources.Select(p => (p.Url, p.ContentHash.ToLowerInvariant())).ToHashSet();
        Require(c.Structures is { Count: > 0 and <= 200 } && c.Items is { Count: > 0 and <= 1000 }, "Discovery collection bounds exceeded.");
        Require(c.Structures!.All(s => s is not null && ValidId(s.Id)), "Invalid structure identity.");
        var ids = c.Structures.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        Require(ids.Count == c.Structures.Count, "Duplicate discovery structure identity.");
        Require(c.Structures.All(s => ExploreTaxonomy.LensOf(s.Id) == s.Lens), "A discovery structure is not in the Explore taxonomy.");
        foreach (var s in c.Structures)
        {
            Require(Lenses.Contains(s.Lens) && Text(s.Label, 200) && Text(s.ReferenceFeatureId, 200)
                && Text(s.Context, 500) && s.PresetIds is { Count: <= 20 } && s.PresetIds.All(ValidId), "Invalid discovery structure.");
            Require(s.ParentId is null || ids.Contains(s.ParentId) && s.ParentId != s.Id, "Invalid discovery parent structure.");
        }
        foreach (var s in c.Structures)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal) { s.Id };
            for (var parent = s.ParentId; parent is not null; parent = c.Structures.Single(x => x.Id == parent).ParentId)
                Require(visited.Add(parent), "Cyclic discovery structure hierarchy.");
        }
        Require(c.Items!.All(i => i is not null && ValidId(i.Id))
            && c.Items.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count() == c.Items.Count, "Invalid or duplicate discovery item identity.");
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var i in c.Items)
        {
            Require(i.Kind is "Announcement" or "ResearchAward" or "ClinicalStudy"
                && Text(i.Title, 500) && Date(i.Date) && Text(i.Summary, 3000), "Invalid discovery item header.");
            Require(i.Domains is { Count: > 0 and <= 8 } && i.Domains.All(d => BiotechTaxonomy.HasDomain(d))
                && i.Domains.Distinct(StringComparer.Ordinal).Count() == i.Domains.Count, "Invalid discovery domains.");
            var source = i.Source;
            Require(source is not null && Https(source.Url) && Text(source.Title, 500) && Text(source.Publisher, 200)
                && Date(source.PublishedAt) && DateTimeOffset.TryParse(source.RetrievedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
                && Text(source.License, 1000) && Regex.IsMatch(source.ContentHash ?? "", "^[a-fA-F0-9]{64}$")
                && Regex.IsMatch(source.SnapshotPath ?? "", "^sources/[a-zA-Z0-9_-]+\\.(txt|json|md)$"), "Invalid discovery source provenance.");
            Require(reviewed.Contains((source!.Url, source.ContentHash!.ToLowerInvariant())), "Discovery source is not registered for this package.");
            if (!hashes.TryGetValue(source.SnapshotPath!, out var hash))
            {
                var bytes = readSnapshot(source.SnapshotPath!);
                Require(bytes is { Length: > 0 and <= 1_000_000 }, "Missing or excessive discovery source snapshot.");
                hash = Convert.ToHexString(SHA256.HashData(bytes!));
                hashes.Add(source.SnapshotPath!, hash);
            }
            Require(string.Equals(hash, source.ContentHash, StringComparison.OrdinalIgnoreCase), "Discovery source snapshot hash mismatch.");
            Require(i.Evidence is not null && i.Evidence.Kind == "EditorialSummary" && Text(i.Evidence.Text, 4000)
                && Text(i.Evidence.Locator, 1000), "Invalid discovery evidence.");
            Require(i.Associations is { Count: <= 30 }, "Discovery items require bounded source-supported associations.");
            foreach (var a in i.Associations!)
                Require(a is not null && ids.Contains(a.StructureId) && Text(a.Role, 200) && Text(a.Context, 1000)
                    && Text(a.Explanation, 2000) && Text(a.Locator, 1000), "Invalid discovery association support.");
            Require(i.Subjects is { Count: <= 30 } && i.Subjects.All(s => s is not null && ValidId(s.Id)
                && Text(s.Label, 500) && Text(s.Kind, 100) && Text(s.Relation, 500)), "Invalid discovery subjects.");
            Require(i.Geography is { Count: <= 250 } && i.Geography.All(g => g is not null && Text(g.Label, 500)
                && double.IsFinite(g.Latitude) && g.Latitude is >= -90 and <= 90
                && double.IsFinite(g.Longitude) && g.Longitude is >= -180 and <= 180
                && Text(g.Role, 200) && Text(g.Context, 1000) && Text(g.Locator, 1000)), "Invalid discovery geographic support.");
            Require(i.PublicCompanies is null || i.PublicCompanies.Count <= 20
                && i.PublicCompanies.All(p => p is not null && Regex.IsMatch(p.Symbol ?? "", "^[A-Z0-9][A-Z0-9.-]{0,11}$")
                    && Text(p.Exchange, 50) && Text(p.Name, 200) && Text(p.Role, 200)
                    && Https(p.SourceUrl) && Text(p.Locator, 1000))
                && i.PublicCompanies.Select(p => p.Symbol).Distinct(StringComparer.Ordinal).Count() == i.PublicCompanies.Count,
                "Invalid discovery public-company support.");
        }
        Require(c.Items.SelectMany(i => i.PublicCompanies ?? []).GroupBy(p => p.Symbol, StringComparer.Ordinal)
            .All(g => g.Select(p => (p.Exchange, p.Name)).Distinct().Count() == 1), "Conflicting public-company identity.");
    }

    private static bool ValidId(string? id) => id is not null && Regex.IsMatch(id, "^[a-z0-9][a-z0-9-]{0,119}$");
    private static bool Text(string? text, int max) => !string.IsNullOrWhiteSpace(text) && text.Length <= max;
    private static bool Date(string? value) => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    private static bool Https(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var value)
        && value.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(value.UserInfo)
        && value.IsDefaultPort && value.HostNameType == UriHostNameType.Dns && value.Host.Contains('.')
        && value.Host != "invalid" && !value.Host.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);
    private static void Require([DoesNotReturnIf(false)] bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
