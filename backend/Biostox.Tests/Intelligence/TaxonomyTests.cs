using Biostox.Domain.Intelligence;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Intelligence;

public sealed class TaxonomyTests
{
    [Fact]
    public void Taxonomy_CoversAllApplicationDomains()
    {
        BiotechTaxonomy.Domains.Select(d => d.Id).Should().BeEquivalentTo(
            ["biopharma", "diagnostics", "synbio", "industrial", "food", "agriculture", "environment", "tools"]);
        BiotechTaxonomy.Domains.Should().OnlyContain(d => d.Version == BiotechTaxonomy.Version);
        BiotechTaxonomy.HasDomain("biopharma").Should().BeTrue();
        BiotechTaxonomy.HasDomain("Biopharma").Should().BeFalse("ids are canonical lowercase");
    }
}
