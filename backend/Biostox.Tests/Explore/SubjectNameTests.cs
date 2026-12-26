using Biostox.Application.Explore;
using Biostox.Application.Explore.Names;
using Biostox.Domain.Intelligence;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>What two names have in common, what a name as a source writes it means, and what a search looks for.</summary>
public sealed class SubjectNameTests
{
    private const SubjectKind Drug = SubjectKind.Intervention;
    private const SubjectKind Condition = SubjectKind.Condition;

    private static readonly SubjectNameBook List = SubjectNameBook.Of([], SubjectNameList.Things, [], []);

    [Theory]
    [InlineData("MK-3475", "mk 3475")]
    [InlineData("Haemophilia A", "Hemophilia A")]
    [InlineData("Sjögren's Disease", "Sjogrens disease")]
    [InlineData("Interferon-α", "Interferon alpha")]
    [InlineData("Paediatric Tumour", "Pediatric tumor")]
    public void SpellingsOfOneName_HaveOneKey(string a, string b) => SubjectNameKey.Of(a).Should().Be(SubjectNameKey.Of(b));

    [Fact]
    public void EveryListedThing_HasItsOwnSubject_AndNoNameMeansTwo()
    {
        SubjectNameList.Things.Should().HaveCountGreaterThan(6_000);
        SubjectNameList.Things.Select(t => t.SubjectId).Should().OnlyHaveUniqueItems();
        SubjectNameList.Things.SelectMany(t => t.OtherNames.Prepend(t.Label).Select(n => (t.Kind, SubjectNameKey.Of(n)))).Should().OnlyHaveUniqueItems();
        SubjectNameList.Things.SelectMany(t => t.OtherNames.Prepend(t.Label)).Should().NotContain(n => n.StartsWith("and ", StringComparison.OrdinalIgnoreCase), "a list was turned around");
    }

    [Fact]
    public void WhatIsLongerThanAnyName_IsNoneAndStaysAsItIs()
    {
        var list = "Pembrolizumab " + string.Concat(Enumerable.Repeat("1,", 50_000));
        SubjectNameParser.IsOneThing(Condition, list).Should().BeFalse();
        SubjectNameParser.IsOneThing(Drug, list).Should().BeFalse();
        SubjectNameParser.Plain(Condition, list).Should().Be(list);
        List.Resolve(Drug, list).Should().BeNull();
    }

    [Theory]
    [InlineData(Drug, "MK-3475", "Pembrolizumab")]
    [InlineData(Drug, "Pembrolizumab 200 mg", "Pembrolizumab")]
    [InlineData(Drug, "pembrolizumab (Keytruda®)", "Pembrolizumab")]
    [InlineData(Drug, "Metformin Hydrochloride Extended-Release Tablets", "Metformin")]
    [InlineData(Drug, "aflibercept-ayyh", "Aflibercept")]
    [InlineData(Drug, "Placebo to Pembrolizumab", null)]
    [InlineData(Drug, "Pembrolizumab + Lenvatinib", null)]
    [InlineData(Drug, "Sodium Chloride", "Sodium chloride")]
    [InlineData(Condition, "NSCLC", "Non-Small Cell Lung Cancer")]
    [InlineData(Condition, "Non-small Cell Lung Cancer (NSCLC)", "Non-Small Cell Lung Cancer")]
    [InlineData(Condition, "Carcinoma, Non-Small-Cell Lung", "Non-Small Cell Lung Cancer")]
    [InlineData(Condition, "HCC - Hepatocellular Carcinoma", "Hepatocellular Carcinoma")]
    [InlineData(Condition, "Hand-foot-and-mouth Disease", "Hand, Foot and Mouth Disease")]
    [InlineData(Condition, "Neoplasms, Head and Neck", "Head and Neck Cancer")]
    [InlineData(Drug, "TS-1", null)]
    [InlineData(Condition, "Breast Cancer (Metastatic)", null)]
    [InlineData(Condition, "Metastatic Breast Cancer", null)]
    [InlineData(Condition, "Irritable Bowel Syndrome (IBS-C)", null)]
    public void ANameAsWritten_MeansWhatItSays_AndNothingWider(SubjectKind kind, string name, string? means)
    {
        var id = List.Resolve(kind, name);
        (id is null ? null : List.Subjects[id].Label).Should().Be(means);
    }

    [Theory]
    [InlineData(Drug, "CMS-D001 100 mg", "CMS-D001")]
    [InlineData(Drug, "High Dose DCSZ11", "DCSZ11")]
    [InlineData(Drug, "Low Dose of KBP-COVID-19", "KBP-COVID-19")]
    [InlineData(Drug, "HRS-7535 Tablets", "HRS-7535")]
    [InlineData(Drug, "CS32582 capsule（high dose）", "CS32582")]
    [InlineData(Drug, "Group B (dexmedetomidine)", "Group B (dexmedetomidine)")]
    [InlineData(Drug, "Experimental: 200mg", "Experimental: 200mg")]
    [InlineData(Drug, "Topical Medication", "Topical Medication")]
    [InlineData(Drug, "Cell Infusion", "Cell Infusion")]
    [InlineData(Condition, "Diabetic Macular Edema (DME)", "Diabetic Macular Edema")]
    [InlineData(Condition, "Breast Cancer, Metastatic", "Metastatic Breast Cancer")]
    [InlineData(Condition, "Nausea, Vomiting and Dizziness", "Nausea, Vomiting and Dizziness")]
    [InlineData(Condition, "Breast Cancer (Advanced/Metastatic)", "Breast Cancer (Advanced/Metastatic)")]
    public void ANameNobodyKnows_LosesOnlyWhatDoesNotChangeIt(SubjectKind kind, string name, string plain) =>
        SubjectNameParser.Plain(kind, name).Should().Be(plain);

    [Fact]
    public void ABrand_MeansItsOneIngredient_AndABrandOfSeveralMeansNone()
    {
        var book = SubjectNameBook.Of([], [], [
            new ApprovalNames(["EXAMPLIA"], ["EXAMPLUMAB"]), new ApprovalNames(["EXAMPLIA"], ["EXAMPLUMAB"]),
            new ApprovalNames(["DUOZEP"], ["EXAMPLUMAB"]), new ApprovalNames(["DUOZEP"], ["OTHERUMAB"]),
            new ApprovalNames(["COMBIVIA"], ["EXAMPLUMAB", "OTHERUMAB"])
        ], []);

        var subject = SubjectKey.Id(Drug, "Examplumab");
        book.Resolve(Drug, "Examplia").Should().Be(subject);
        book.Subjects[subject].Label.Should().Be("Examplumab", "approvals write names in capitals");
        book.Resolve(Drug, "Duozep").Should().BeNull();
        book.Resolve(Drug, "Combivia").Should().BeNull();
    }

    [Fact]
    public void NamesThatStudiesRegister_AreLearned_WhenACodeOrSeveralStudiesSaySo()
    {
        var book = SubjectNameBook.Of([], [new NamedThing(Drug, "Examplumab", [])], [], [
            new StudyNames("a", "Examplumab", ["EX-1234", "Exampliq", "GLP-1 RA"]),
            new StudyNames("b", "Examplumab 10 mg", ["Exampliq"]),
            // One study calls it something nobody else does.
            new StudyNames("c", "Examplumab", ["Wonderdrug"]),
            // A placebo's other names are no names of the drug.
            new StudyNames("d", "Placebo", ["Examplumab", "NX-9999"])
        ]);

        var subject = SubjectKey.Id(Drug, "Examplumab");
        book.Resolve(Drug, "EX 1234").Should().Be(subject);
        book.Resolve(Drug, "Exampliq").Should().Be(subject);
        book.Resolve(Drug, "Wonderdrug").Should().BeNull();
        book.Resolve(Drug, "GLP-1 RA").Should().BeNull("it is a class of drugs");
        book.Resolve(Drug, "NX-9999").Should().BeNull();
    }

    [Fact]
    public void ANewDrug_IsOneSubject_UnderItsGenericName()
    {
        var book = SubjectNameBook.Of([], [new NamedThing(Drug, "AB-1234", [])], [], [
            new StudyNames("a", "AB-1234", ["examplanib"]), new StudyNames("b", "examplanib", ["AB-1234"]),
            new StudyNames("c", "TK-9999", ["newlinib"]), new StudyNames("d", "newlinib", ["TK-9999"])
        ]);

        book.Subjects[book.Resolve(Drug, "AB-1234")!].Label.Should().Be("Examplanib", "the list still has its code");
        book.Subjects[book.Resolve(Drug, "TK-9999")!].Label.Should().Be("Newlinib");
        book.Resolve(Drug, "newlinib").Should().Be(book.Resolve(Drug, "TK-9999"));
    }

    [Fact]
    public void WhatACuratorApproved_ComesFirst_AndNamesNeverMeanASubjectThatIsAName()
    {
        var lung = SubjectKey.Id(Condition, "Lung Cancer");
        var book = SubjectNameBook.Of(
            [new ReviewedName(Condition, "Lung Carcinoma", lung, "Lung Cancer")],
            [new NamedThing(Condition, "Lung Cancer", []), new NamedThing(Condition, "Lung Carcinoma", ["Carcinoma of the Lung"])], [], []);

        book.Resolve(Condition, "Lung Carcinoma").Should().Be(lung);
        book.Resolve(Condition, "Carcinoma of the Lung").Should().Be(lung, "it meant the subject that is another name now");
        book.Subjects.Should().ContainSingle();
    }

    [Theory]
    [InlineData("keytruda nsclc", new[] { "keytruda", "nsclc" }, new[] { "Pembrolizumab", "Non-Small Cell Lung Cancer" })]
    [InlineData("non small cell lung cancer survival", new[] { "non small cell lung cancer", "survival" }, new[] { "Non-Small Cell Lung Cancer", null })]
    [InlineData("\"keytruda\"", new[] { "\"keytruda\"" }, new string?[] { null })]
    [InlineData("keytruda -nsclc", new[] { "keytruda -nsclc" }, new string?[] { null })]
    [InlineData("keytruda or opdivo", new[] { "keytruda or opdivo" }, new string?[] { null })]
    public void ASearch_FindsTheNamesInIt_LongestFirst(string query, string[] typed, string?[] means)
    {
        var terms = SubjectNameSearch.Terms(query, key => List.Names.Where(n => n.Key == key).Select(n => ((string, IReadOnlyList<string>)?)
            (List.Subjects[n.SubjectId].Label, List.Names.Where(o => o.SubjectId == n.SubjectId).Select(o => o.Label).ToList())).FirstOrDefault());
        terms.Select(t => t.Typed).Should().Equal(typed);
        terms.Select(t => t.Means).Should().Equal(means);
    }

    [Theory]
    [InlineData("CAR-T lupus", "CAR-T")]
    [InlineData("CAR T cells lupus", "CAR T cells")]
    [InlineData("chimeric antigen receptor lupus", "chimeric antigen receptor")]
    public void ASearchForAKindOfTreatment_FindsEveryWayToWriteIt(string query, string typed)
    {
        var terms = SubjectNameSearch.Terms(query, _ => null);
        terms.Select(t => t.Typed).Should().Equal(typed, "lupus");
        terms[0].Text.Should().Contain("CAR T").And.Contain("\"CAR T cell\" OR \"CAR T-cell\"").And.ContainEquivalentOf("chimeric antigen receptor");
        SubjectNameSearch.Terms("PD1", _ => null).Single().Text.Should().Contain("\"PD-1\"").And.Contain("\"Programmed death 1\"");
        SubjectNameSearch.Terms("antibody-drug conjugates", _ => null).Single().Text.Should().NotContain("ADC", "nobody typed the short form");
    }

    [Fact]
    public void ASearchTerm_LooksForEveryName_ACodeInEachSpelling_AndNoShortFormNobodyTyped()
    {
        var term = SubjectNameSearch.Terms("examplia", _ => ("Examplumab", ["Examplumab", "EX-1234", "EXP", "Examplia"])).Should().ContainSingle().Which;
        term.Text.Should().Be("examplia OR Examplumab OR \"EX-1234\" OR \"EX 1234\" OR \"EX1234\"");
        term.RankText.Should().Be("examplia OR Examplumab");
        new SearchTerm("nsclc", "Non-Small Cell Lung Cancer", ["Carcinoma, Non-Small-Cell Lung", "Cancer or Tumor"]).Text
            .Should().Be("nsclc OR Carcinoma Non Small Cell Lung OR \"Cancer or Tumor\"");
        SubjectNameSearch.Terms("CD19 il-23 phase 3", _ => null).Select(t => t.Text).Should()
            .Equal("CD19 OR \"CD-19\" OR \"CD 19\" OR \"CD19\"", "il-23 OR \"il-23\" OR \"il 23\" OR \"il23\"", "phase 3");
        SubjectNameSearch.Keys("examplia trial").Should().BeEquivalentTo("examplia", "exampliatrial", "trial");
    }
}
