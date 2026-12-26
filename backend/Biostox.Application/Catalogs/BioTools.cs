using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Biostox.Application.Common;
using Biostox.Domain.Catalogs;

namespace Biostox.Application.Catalogs;

/// <summary>
/// The EDAM topics and operations that become Catalogs tags (<c>catalog/browse/biotools-edam.json</c>, embedded).
/// Terms it doesn't list add no tag; an entry with none gets <see cref="FallbackTag"/>.
/// </summary>
public sealed partial class BioToolsVocabulary
{
    private readonly Dictionary<string, string> _tags;

    public BioToolsVocabulary() : this(Read()) { }

    internal BioToolsVocabulary(byte[] json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Revision = root.GetProperty("revision").GetString() ?? throw new InvalidOperationException("The EDAM table has no revision.");
        FallbackTag = root.GetProperty("fallbackTag").GetString() ?? "";
        _tags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var section in new[] { "topics", "operations" })
            foreach (var term in root.GetProperty(section).EnumerateObject())
            {
                var tag = term.Value.GetProperty("tag").GetString();
                if (!EdamId().IsMatch(term.Name) || tag is null || !CatalogSeed.Slug().IsMatch(tag) || CatalogTags.IsRetired(tag)
                    || !_tags.TryAdd(term.Name, tag))
                    throw new InvalidOperationException($"Invalid EDAM table entry {term.Name}.");
            }
        if (!CatalogSeed.Slug().IsMatch(FallbackTag) || _tags.Count == 0)
            throw new InvalidOperationException("The EDAM table is empty or its fallback tag is invalid.");
    }

    public string Revision { get; }

    public string FallbackTag { get; }

    /// <summary>The tag for an EDAM term URI (<c>http://edamontology.org/topic_0622</c>), or null.</summary>
    public string? TagOf(string? uri)
    {
        if (uri is null)
            return null;
        var id = uri[(uri.LastIndexOf('/') + 1)..];
        return _tags.GetValueOrDefault(id);
    }

    private static byte[] Read()
    {
        using var stream = typeof(BioToolsVocabulary).Assembly.GetManifestResourceStream("Biostox.Catalogs.biotools-edam.json")
            ?? throw new InvalidOperationException("The bundled EDAM table is missing.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    [GeneratedRegex("^(topic|operation)_[0-9]{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex EdamId();
}

/// <summary>
/// bio.tools registry records as Catalogs drafts, deterministically: an explicit OSI-approved licence
/// puts a tool in Open Source Software, a reported commercial cost in Commercial Software, the "Database portal" tool
/// type in Datasets; a tool none of these apply to is skipped. Tags come from its EDAM terms
/// (<see cref="BioToolsVocabulary"/>). Text is kept as plain text; links are the tool's https homepage or its registry
/// page. Registry metadata is CC BY 4.0.
/// </summary>
public static partial class BioToolsRecords
{
    public const string SourceKey = "biotools";
    public const string IdPrefix = "biotools-";
    public const string RegistryUrl = "https://bio.tools/";
    public const int MaxTags = 8;
    public const string DefaultDescription = "Listed in the bio.tools registry.";

    /// <summary>SPDX ids of OSI-approved licences (each also with <c>-only</c>, <c>-or-later</c> or <c>+</c>).</summary>
    private static readonly HashSet<string> OsiLicenses = new(StringComparer.Ordinal)
    {
        "0BSD", "AFL-3.0", "AGPL-3.0", "Apache-1.1", "Apache-2.0", "APSL-2.0", "Artistic-1.0", "Artistic-2.0", "BSD-1-Clause",
        "BSD-2-Clause", "BSD-2-Clause-Patent", "BSD-3-Clause", "BSL-1.0", "CDDL-1.0", "CECILL-2.1", "CPAL-1.0", "CPL-1.0", "ECL-2.0",
        "EFL-2.0", "EPL-1.0", "EPL-2.0", "EUPL-1.1", "EUPL-1.2", "GPL-2.0", "GPL-3.0", "ISC", "LGPL-2.0", "LGPL-2.1", "LGPL-3.0",
        "LPL-1.02", "MIT", "MIT-0", "MPL-1.1", "MPL-2.0", "MS-PL", "MS-RL", "NCSA", "OFL-1.1", "OSL-3.0", "PostgreSQL", "Python-2.0",
        "UPL-1.0", "Unlicense", "Zlib", "ZPL-2.0", "ZPL-2.1"
    };

    private static readonly HashSet<string> OrganizationEntities = new(StringComparer.Ordinal) { "Institute", "Consortium", "Project", "Division" };

    public static string IdOf(string biotoolsId)
    {
        var slug = NonSlug().Replace(biotoolsId.ToLowerInvariant(), "-").Trim('-');
        var id = IdPrefix + slug;
        return id.Length <= CatalogEntry.MaxIdLength ? id : id[..CatalogEntry.MaxIdLength].TrimEnd('-');
    }

    public static bool IsOsiLicense(string? license)
    {
        if (string.IsNullOrEmpty(license))
            return false;
        var id = license.EndsWith('+') ? license[..^1]
            : license.EndsWith("-or-later", StringComparison.Ordinal) ? license[..^"-or-later".Length]
            : license.EndsWith("-only", StringComparison.Ordinal) ? license[..^"-only".Length]
            : license;
        return OsiLicenses.Contains(id);
    }

    /// <summary>The draft for one registry record, or null when it is malformed or fits no catalog.</summary>
    public static CatalogDraft? Map(JsonElement tool, BioToolsVocabulary vocabulary, DateTimeOffset now)
    {
        if (tool.ValueKind != JsonValueKind.Object)
            return null;
        var native = String(tool, "biotoolsID");
        if (native is null || !NativeId().IsMatch(native))
            return null;
        var name = Plain(String(tool, "name"), CatalogEntry.MaxNameLength + 1);
        if (name.Length is 0 or > CatalogEntry.MaxNameLength)
            return null;

        var types = Strings(tool, "toolType").ToList();
        var license = Plain(String(tool, "license"), CatalogEntry.MaxLicenseLength + 1);
        var memberships = new List<string>();
        if (types.FirstOrDefault() == "Database portal")
            memberships.Add("datasets");
        if (IsOsiLicense(license))
            memberships.Add("open-source-software");
        if (String(tool, "cost") == "Commercial")
            memberships.Add("commercial-software");
        if (types.Contains("Database portal") && !memberships.Contains("datasets"))
            memberships.Add("datasets");
        if (memberships.Count == 0)
            return null;

        var terms = Objects(tool, "topic").Select(t => String(t, "uri"))
            .Concat(Objects(tool, "function").SelectMany(f => Objects(f, "operation")).Select(o => String(o, "uri")));
        var tags = terms.Select(vocabulary.TagOf).OfType<string>().Distinct(StringComparer.Ordinal).Take(MaxTags).ToList();
        if (tags.Count == 0)
            tags.Add(vocabulary.FallbackTag);

        var registryPage = RegistryUrl + Uri.EscapeDataString(native);
        var homepage = String(tool, "homepage");
        var website = homepage is { Length: <= CatalogEntry.MaxUrlLength } && UntrustedText.IsClean(homepage) && PublicWebsite.IsSecure(homepage) ? homepage : registryPage;
        var description = Plain(String(tool, "description"), int.MaxValue);
        if (description.Length > CatalogEntry.MaxDescriptionLength)
        {
            var end = char.IsHighSurrogate(description[CatalogEntry.MaxDescriptionLength - 2]) ? CatalogEntry.MaxDescriptionLength - 2 : CatalogEntry.MaxDescriptionLength - 1;
            description = description[..end].TrimEnd() + "…";
        }
        if (description.Length == 0)
            description = DefaultDescription;
        var organization = Objects(tool, "credit")
            .Where(c => String(c, "typeEntity") is { } entity && OrganizationEntities.Contains(entity))
            .Select(c => Plain(String(c, "name"), CatalogEntry.MaxOrganizationLength + 1))
            .FirstOrDefault(n => n.Length is > 0 and <= CatalogEntry.MaxOrganizationLength);
        var updated = DateTimeOffset.TryParse(String(tool, "lastUpdate"), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed) && parsed <= now ? parsed : now;

        return new CatalogDraft(IdOf(native), name, description, website, organization,
            license.Length is > 0 and <= CatalogEntry.MaxLicenseLength ? license : null,
            memberships.Select(c => (c, (IReadOnlyList<string>)tags)).ToList(),
            [new CatalogSourceView($"{name} in the bio.tools registry", registryPage,
                updated.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))],
            CatalogOrigins.BioTools, CatalogEntry.BioToolsKey, native, updated);
    }

    /// <summary>Text with control characters and runs of whitespace collapsed to single spaces, cut at <paramref name="max"/>.</summary>
    private static string Plain(string? value, int max)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        var text = new StringBuilder(Math.Min(value.Length, max));
        var space = false;
        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                space = text.Length > 0;
                continue;
            }
            if (space)
                text.Append(' ');
            space = false;
            text.Append(c);
            if (text.Length >= max)
                break;
        }
        return text.ToString();
    }

    /// <summary>A string member (a lone surrogate read as U+FFFD, <see cref="UntrustedText.Read"/>), or null.</summary>
    private static string? String(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String ? UntrustedText.Read(p) : null;

    private static IEnumerable<JsonElement> Objects(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.Array
            ? p.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)
            : [];

    private static IEnumerable<string> Strings(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.Array
            ? p.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(UntrustedText.Read)
            : [];

    [GeneratedRegex("^[A-Za-z0-9._~-]{1,200}$", RegexOptions.CultureInvariant)]
    private static partial Regex NativeId();

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonSlug();
}
