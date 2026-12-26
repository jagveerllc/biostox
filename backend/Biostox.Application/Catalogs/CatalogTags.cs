using System.Text.Json;

namespace Biostox.Application.Catalogs;

/// <summary>
/// The Catalogs tag vocabulary (<c>catalog/browse/tags.json</c>, embedded): a tag's label is the table's (acronyms and
/// hyphenated words, "RNA biology") or else its slug with spaces and a capital first letter; a retired slug
/// ("industrial-biotechnology") stands for the tag that replaced it, so curators' tags and tag filters are mapped to
/// it. The bundled data never uses a retired slug (the builders and <see cref="CatalogSeed"/> refuse one).
/// </summary>
public static class CatalogTags
{
    private static readonly Lazy<Table> Vocabulary = new(() => Read(ReadResource()));

    public static string Label(string tag) => Vocabulary.Value.Labels.TryGetValue(tag, out var label) ? label : DefaultLabel(tag);

    public static IReadOnlyList<string> Labels(IEnumerable<string> tags) => tags.Select(Label).ToList();

    /// <summary>The tag a retired slug stands for; any other tag is itself.</summary>
    public static string Current(string tag) => Vocabulary.Value.Aliases.GetValueOrDefault(tag, tag);

    public static bool IsRetired(string tag) => Vocabulary.Value.Aliases.ContainsKey(tag);

    public static string DefaultLabel(string tag)
    {
        var words = tag.Replace('-', ' ');
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }

    internal sealed record Table(IReadOnlyDictionary<string, string> Labels, IReadOnlyDictionary<string, string> Aliases);

    internal static Table Read(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1)
            throw new InvalidOperationException("The tag table has an unknown schema version.");
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in root.GetProperty("labels").EnumerateObject())
            if (!CatalogSeed.Slug().IsMatch(entry.Name) || entry.Value.GetString() is not { Length: > 0 and <= 60 } label || !labels.TryAdd(entry.Name, label))
                throw new InvalidOperationException($"Invalid tag label for {entry.Name}.");
        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in root.GetProperty("aliases").EnumerateObject())
            if (!CatalogSeed.Slug().IsMatch(entry.Name) || entry.Value.GetString() is not { } current || !CatalogSeed.Slug().IsMatch(current)
                || !aliases.TryAdd(entry.Name, current))
                throw new InvalidOperationException($"Invalid retired tag {entry.Name}.");
        if (aliases.Values.FirstOrDefault(aliases.ContainsKey) is { } chained)
            throw new InvalidOperationException($"The retired tag {chained} is named as another's replacement.");
        return new Table(labels, aliases);
    }

    private static byte[] ReadResource()
    {
        using var stream = typeof(CatalogTags).Assembly.GetManifestResourceStream("Biostox.Catalogs.tags.json")
                           ?? throw new InvalidOperationException("The bundled tag table is missing.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }
}
