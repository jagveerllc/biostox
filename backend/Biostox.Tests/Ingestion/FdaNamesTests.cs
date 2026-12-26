using Biostox.Infrastructure.Ingestion;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Ingestion;

/// <summary>openFDA's capitals become the casing FDA's announcements use; mixed-case source text is left alone.</summary>
public class FdaNamesTests
{
    [Theory]
    [InlineData("EYDENZELT", "Eydenzelt")]
    [InlineData("ONSWIK", "Onswik")]
    [InlineData("NOVOLOG MIX 70/30", "Novolog Mix 70/30")]
    [InlineData("ADVAIR HFA", "Advair HFA")]
    [InlineData("WELLBUTRIN XL", "Wellbutrin XL")]
    [InlineData("AUVI-Q", "Auvi-Q")]
    [InlineData("MOM'S CHOICE", "Mom's Choice")]
    [InlineData("NOVOSEVEN RT", "Novoseven RT")]
    [InlineData("HepQuant SHUNT® Liver Diagnostic Test", "HepQuant SHUNT® Liver Diagnostic Test")]
    [InlineData("IsoPSA Assay", "IsoPSA Assay")]
    public void Brand_IsTitleCased_OnlyWhenAllCapitals(string source, string expected) =>
        FdaNames.Brand(source).Should().Be(expected);

    [Theory]
    [InlineData("INSULIN EFSITORA ALFA-GOBE", "insulin efsitora alfa-gobe")]
    [InlineData("AFLIBERCEPT-BOAV", "aflibercept-boav")]
    [InlineData("HEPATITIS B VACCINE (RECOMBINANT)", "hepatitis B vaccine (recombinant)")]
    [InlineData("N-ACETYLCYSTEINE", "N-acetylcysteine")]
    [InlineData("COAGULATION FACTOR VIIA (RECOMBINANT)", "coagulation factor VIIa (recombinant)")]
    [InlineData("ANTIHEMOPHILIC FACTOR VIII", "antihemophilic factor VIII")]
    [InlineData("SODIUM IODIDE I-131", "sodium iodide I-131")]
    [InlineData("Multi-analyte test system", "Multi-analyte test system")]
    public void Generic_IsLowerCased_KeepingLettersNumeralsAndNumbers(string source, string expected) =>
        FdaNames.Generic(source).Should().Be(expected);

    [Fact]
    public void Leading_CapitalizesAGenericNameThatStartsATitle()
    {
        FdaNames.Leading(FdaNames.Generic("INSULIN GLARGINE")).Should().Be("Insulin glargine");
        FdaNames.Leading("N-acetylcysteine").Should().Be("N-acetylcysteine");
        FdaNames.Leading("").Should().Be("");
    }
}
