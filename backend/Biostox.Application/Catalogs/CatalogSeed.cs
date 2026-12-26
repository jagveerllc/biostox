using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Biostox.Domain.Catalogs;

namespace Biostox.Application.Catalogs;

/// <summary>A bundled entry, the file it came from and that file's review date.</summary>
public sealed record CatalogSeedEntry(CatalogItem Item, string Origin, DateOnly ReviewedOn);

/// <summary>One bundled catalog file (<c>catalog/browse/collection.json</c> or <c>biodev.json</c>).</summary>
public sealed record CatalogSeedFile(int SchemaVersion, string Revision, string ReviewedOn,
    IReadOnlyList<CatalogDefinition>? Catalogs, IReadOnlyList<CatalogItem> Items);

/// <summary>
/// The entries bundled with this application, validated before anything is imported: the reviewed directory
/// (<c>collection.json</c>, whose catalogs must be <see cref="CatalogDefinitions"/>) and the reviewed Bio.Dev import
/// (<c>biodev.json</c>). Every entry has an https website, sourced evidence and tagged memberships of known catalogs;
/// ids are unique across both files. No network call occurs.
/// </summary>
public sealed partial class CatalogSeed
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public CatalogSeed() : this(Read("collection.json"), Read("biodev.json")) { }

    internal CatalogSeed(byte[] directory, byte[] bioDev)
    {
        var curated = Parse(directory);
        Require(curated.Catalogs is { } catalogs && catalogs.SequenceEqual(CatalogDefinitions.All),
            "The bundled directory's catalogs differ from CatalogDefinitions.");
        var imported = Parse(bioDev);
        Require(imported.Catalogs is null, "The Bio.Dev import must not define catalogs.");
        Entries = EntriesOf(curated, CatalogOrigins.Curated).Concat(EntriesOf(imported, CatalogOrigins.BioDev)).ToArray();
        Require(Entries.Select(e => e.Item.Id).Distinct(StringComparer.Ordinal).Count() == Entries.Count,
            "Bundled catalog ids must be unique across files.");
        Revision = $"{curated.Revision}+{imported.Revision}";
    }

    public IReadOnlyList<CatalogSeedEntry> Entries { get; }

    public string Revision { get; }

    private static IEnumerable<CatalogSeedEntry> EntriesOf(CatalogSeedFile file, string origin)
    {
        var reviewed = DateOnly.ParseExact(file.ReviewedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return file.Items.Select(item => new CatalogSeedEntry(item, origin, reviewed));
    }

    private static byte[] Read(string name)
    {
        using var stream = typeof(CatalogSeed).Assembly.GetManifestResourceStream($"Biostox.Catalogs.{name}")
            ?? throw new InvalidOperationException($"The bundled catalog file {name} is missing.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static CatalogSeedFile Parse(byte[] package)
    {
        var file = JsonSerializer.Deserialize<CatalogSeedFile>(package, Json)
            ?? throw new InvalidOperationException("A bundled catalog file is empty.");
        Validate(file);
        return file;
    }

    private static void Validate(CatalogSeedFile file)
    {
        Require(file.SchemaVersion == 1 && Text(file.Revision, 80) && Date(file.ReviewedOn),
            "Invalid catalog version or review date.");
        Require(file.Items is { Count: > 0 and <= 5000 }, "Invalid directory size.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in file.Items)
        {
            Require(item is not null && Id(item.Id) && ids.Add(item.Id) && Text(item.Name, 160)
                && Text(item.Description, 1600) && Url(item.Website)
                && (item.Organization is null || Text(item.Organization, 160))
                && (item.License is null || Text(item.License, CatalogEntry.MaxLicenseLength)), "Invalid or duplicate catalog item.");
            Require(item.Memberships is { Count: > 0 and <= CatalogEntry.MaxMemberships } && item.Sources is { Count: > 0 and <= 8 },
                "Every item needs catalog memberships and source evidence.");
            var memberships = new HashSet<string>(StringComparer.Ordinal);
            foreach (var membership in item.Memberships)
                Require(membership is not null && CatalogDefinitions.IsCatalog(membership.CatalogId)
                    && memberships.Add(membership.CatalogId) && membership.Tags is { Count: > 0 and <= CatalogEntry.MaxTags }
                    && membership.Tags.All(Id) && membership.Tags.Distinct(StringComparer.Ordinal).Count() == membership.Tags.Count
                    && !membership.Tags.Any(CatalogTags.IsRetired),
                    "Invalid catalog membership or scoped tags (or a retired tag).");
            Require(!memberships.Contains("open-source-software") || item.License is not null,
                "Open-source entries must state their licence.");
            foreach (var source in item.Sources)
                Require(source is not null && Text(source.Title, 300) && Url(source.Url) && Date(source.AccessedOn)
                    && string.CompareOrdinal(source.AccessedOn, file.ReviewedOn) <= 0,
                    "Invalid source evidence or review date.");
        }
    }

    private static bool Text(string? value, int max) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= max && value == value.Trim();
    private static bool Id(string? value) => value is { Length: > 0 and <= 120 } && Slug().IsMatch(value);
    private static bool Date(string? value) => DateOnly.TryParseExact(value, "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    private static bool Url(string? value) => Text(value, 2000) && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && !string.IsNullOrWhiteSpace(uri.Host) && uri.UserInfo.Length == 0;
    private static void Require([DoesNotReturnIf(false)] bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    internal static partial Regex Slug();
}
