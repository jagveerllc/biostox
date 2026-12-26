using System.Text;
using Biostox.Application.Catalogs;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Catalogs;

/// <summary>The Catalogs tag vocabulary (catalog/browse/tags.json, S2 F12): labels, retired slugs and the bundled data's use of them.</summary>
public sealed class CatalogTagsTests
{
    [Theory]
    [InlineData("rna-biology", "RNA biology")]
    [InlineData("mrna", "mRNA")]
    [InlineData("digital-pcr", "Digital PCR")]
    [InlineData("genomics", "Genomics")]
    [InlineData("industrial-biotech", "Industrial biotech")]
    [InlineData("a-tag-nobody-listed", "A tag nobody listed")]
    public void Label_IsTheTablesOrTheSlugInWords(string tag, string label) => CatalogTags.Label(tag).Should().Be(label);

    [Theory]
    [InlineData("industrial-biotechnology", "industrial-biotech")]
    [InlineData("agriculture", "agricultural-biotech")]
    [InlineData("visualization", "data-visualization")]
    [InlineData("automation", "lab-automation")]
    [InlineData("genomics", "genomics")]
    public void ARetiredSlug_StandsForItsReplacement(string tag, string current) => CatalogTags.Current(tag).Should().Be(current);

    /// <summary>Every tag the bundled entries and the EDAM table use is current, and no two are near-duplicates.</summary>
    [Fact]
    public void TheBundledVocabulary_HasNoRetiredTagsOrNearDuplicates()
    {
        var seed = new CatalogSeed();
        var tags = seed.Entries.SelectMany(e => e.Item.Memberships).SelectMany(m => m.Tags).ToHashSet(StringComparer.Ordinal);
        var edam = File.ReadAllText(Path.Combine(Repository.Root, "catalog/browse/biotools-edam.json"));
        tags.UnionWith(System.Text.RegularExpressions.Regex.Matches(edam, "\"tag\": \"([a-z0-9-]+)\"").Select(m => m.Groups[1].Value));

        tags.Should().HaveCountGreaterThan(100).And.NotContain(t => CatalogTags.IsRetired(t));
        tags.Select(CatalogTags.Label).Should().OnlyHaveUniqueItems(l => l.ToLowerInvariant());
        foreach (var tag in tags)
            tags.Should().NotContain(other => other != tag && other.StartsWith(tag, StringComparison.Ordinal) && char.IsLetter(other[tag.Length]),
                $"'{tag}' and a longer spelling of it would be near-duplicates (retire one in tags.json)");
    }

    [Fact]
    public void TheTable_RefusesBadEntries_AndChainedRetirements()
    {
        static CatalogTags.Table Read(string json) => CatalogTags.Read(Encoding.UTF8.GetBytes(json));

        Read("""{"schemaVersion":1,"labels":{"rna-biology":"RNA biology"},"aliases":{"rna":"rna-biology"}}""").Aliases["rna"].Should().Be("rna-biology");
        FluentActions.Invoking(() => Read("""{"schemaVersion":1,"labels":{"Not A Slug":"x"},"aliases":{}}""")).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => Read("""{"schemaVersion":1,"labels":{},"aliases":{"a":"b","b":"c"}}""")).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => Read("""{"schemaVersion":2,"labels":{},"aliases":{}}""")).Should().Throw<InvalidOperationException>();
    }
}
