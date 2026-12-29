using Jagveer.Platform.Contracts.Problems;
using System.Text.Json;
using Biostox.Api.Auth;
using Biostox.Application.Catalogs;
using Biostox.Application.Common;
using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Catalogs;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using FluentValidation.TestHelper;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Biostox.Tests.Catalogs;

public sealed class CatalogTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CatalogItem Tool(string id = "model", string website = "https://example.org/model") =>
        new(id, "Research model", "A biological research model.", website, "Lab", "MIT",
            [new("ml-models", ["structure-prediction"]), new("open-source-software", ["protein-analysis"])],
            [new("Model documentation", "https://example.org/docs", "2026-11-04")]);

    private static byte[] Directory(params CatalogItem[] items) => JsonSerializer.SerializeToUtf8Bytes(
        new CatalogSeedFile(1, "test.1", "2026-11-04", CatalogDefinitions.All, items), Json);

    private static byte[] BioDev(params CatalogItem[] items) => JsonSerializer.SerializeToUtf8Bytes(
        new CatalogSeedFile(1, "test.2", "2026-12-07", null, items), Json);

    [Fact]
    public void ShippedSeed_IsTheReviewedDirectoryPlusTheBioDevImport_WithOneIdentityPerTool()
    {
        var seed = new CatalogSeed();
        seed.Entries.Count(e => e.Origin == CatalogOrigins.Curated).Should().Be(107);
        seed.Entries.Count(e => e.Origin == CatalogOrigins.BioDev).Should().Be(36);
        seed.Entries.Should().OnlyContain(e => e.Item.Sources.Count > 0 && e.Item.Memberships.Count > 0);
        seed.Entries.Where(e => e.Item.Memberships.Any(m => m.CatalogId == "open-source-software")).Should().OnlyContain(e => e.Item.License != null);

        // No Bio.Dev tool repeats a reviewed entry: neither its website nor (for a website shared by several) its name.
        var curated = seed.Entries.Where(e => e.Origin == CatalogOrigins.Curated)
            .Select(e => new
            {
                e.Item.Id, Website = CatalogIdentity.Website(e.Item.Website), Name = CatalogIdentity.Name(e.Item.Name),
                Catalogs = e.Item.Memberships.Select(m => m.CatalogId).ToList()
            }).ToList();
        foreach (var tool in seed.Entries.Where(e => e.Origin == CatalogOrigins.BioDev))
            CatalogIdentity.Match(curated, tool.Item.Website, tool.Item.Name, CatalogDefinitions.All.Select(c => c.Id).ToList(),
                c => c.Website, c => c.Name, c => c.Catalogs).Should().BeNull(tool.Item.Id);
        seed.Entries.Single(e => e.Item.Id == "samtools").Item.License.Should().Be("MIT");
        seed.Entries.Single(e => e.Item.Id == "samtools").ReviewedOn.Should().Be(new DateOnly(2026, 12, 7));
    }

    [Fact]
    public void Seed_RejectsUnsafeLinks_UnknownCatalogs_AndUnsourcedEntries()
    {
        var tool = Tool();
        foreach (var invalid in new[]
        {
            tool with { Website = "javascript:alert(1)" },
            tool with { Website = "http://example.org/model" },
            tool with { Sources = [] },
            tool with { Sources = [tool.Sources[0] with { Url = "https://secret@example.org/docs" }] },
            tool with { Sources = [tool.Sources[0] with { AccessedOn = "2030-01-01" }] },
            tool with { Memberships = [new("invented", ["tag"])] },
            tool with { Memberships = [new("ml-models", ["tag", "tag"])] },
            tool with { Memberships = [new("ml-models", ["tag"]), new("ml-models", ["other"])] },
            tool with { Memberships = [new("ml-models", ["Not a tag"])] },
            tool with { License = null }
        })
            FluentActions.Invoking(() => new CatalogSeed(Directory(invalid), BioDev(Tool("other", "https://example.org/other"))))
                .Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => new CatalogSeed(Directory(tool, tool), BioDev(Tool("other"))))
            .Should().Throw<InvalidOperationException>("ids are unique in a file");
        FluentActions.Invoking(() => new CatalogSeed(Directory(tool), BioDev(Tool())))
            .Should().Throw<InvalidOperationException>("ids are unique across files");
        var renamed = JsonSerializer.SerializeToUtf8Bytes(new CatalogSeedFile(1, "test.1", "2026-11-04",
            [CatalogDefinitions.All[0] with { Name = "Models" }, .. CatalogDefinitions.All.Skip(1)], [tool]), Json);
        FluentActions.Invoking(() => new CatalogSeed(renamed, BioDev(Tool("other"))))
            .Should().Throw<InvalidOperationException>("the directory's catalogs are the code's");
        new CatalogSeed(Directory(tool), BioDev(Tool("other"))).Entries.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("https://www.Example.org/Tool/", "example.org/tool")]
    [InlineData("http://example.org/tool", "example.org/tool")]
    [InlineData("https://example.org:8443/tool?x=1", "example.org:8443/tool?x=1")]
    [InlineData("https://github.com/MouseLand/cellpose", "github.com/mouseland/cellpose")]
    public void Identity_NormalizesWebsites(string url, string normalized) =>
        CatalogIdentity.Website(url).Should().Be(normalized);

    [Fact]
    public void Identity_MatchesByWebsite_ThenByNameWithinACatalog_AndASharedWebsiteNeedsTheName()
    {
        var stored = new[]
        {
            new { Id = "esm-2", Website = CatalogIdentity.Website("https://github.com/facebookresearch/esm"), Name = CatalogIdentity.Name("ESM-2"), Catalogs = new[] { "ml-models" } },
            new { Id = "esmfold", Website = CatalogIdentity.Website("https://github.com/facebookresearch/esm"), Name = CatalogIdentity.Name("ESMFold"), Catalogs = new[] { "ml-models" } },
            new { Id = "scvi-tools", Website = CatalogIdentity.Website("https://scvi-tools.org"), Name = CatalogIdentity.Name("scvi-tools"), Catalogs = new[] { "open-source-software" } },
            new { Id = "vega", Website = CatalogIdentity.Website("https://www.pacb.com/vega/"), Name = CatalogIdentity.Name("Vega"), Catalogs = new[] { "instruments" } }
        };
        string? Match(string website, string name, string catalog = "open-source-software") =>
            CatalogIdentity.Match(stored, website, name, [catalog], s => s.Website, s => s.Name, s => s.Catalogs)?.Id;

        Match("https://www.scvi-tools.org/", "Something else").Should().Be("scvi-tools");
        Match("https://example.org/", "SCVI Tools").Should().Be("scvi-tools");
        Match("https://example.org/", "SCVI Tools", "datasets").Should().BeNull("a name alone matches only within a catalog");
        Match("https://vega.example.org/", "VEGA").Should().BeNull("a software tool named like an instrument stays separate");
        Match("https://github.com/facebookresearch/esm/", "ESMFold").Should().Be("esmfold");
        Match("https://github.com/facebookresearch/esm", "ESM 3").Should().BeNull("the shared website is ambiguous and the name is new");
        Match("https://example.org/", "Unknown").Should().BeNull();
    }

    [Fact]
    public void Search_PrefixesWords_AndEscapesTheNamePattern()
    {
        CatalogSearch.Terms("Structure  prediction, AlphaFold-2 & <b>").Should().Equal("structure", "prediction", "alphafold", "2", "b");
        CatalogSearch.TsQuery(["alpha", "fold"]).Should().Be("alpha:* & fold:*");
        CatalogSearch.Terms("':*|!()").Should().BeEmpty();
        CatalogSearch.NamePattern(@"50%_\x").Should().Be(@"%50\%\_\\x%");
    }

    [Fact]
    public void Criteria_RejectUnknownCatalogs_AndTagsOutsideACatalog()
    {
        CatalogSearch.Criteria("ml-models", "  alpha ", ["structure-prediction", "structure-prediction"])
            .Should().BeEquivalentTo(new CatalogCriteria("ml-models", "alpha", ["structure-prediction"]));
        CatalogSearch.Criteria(null, " ", null).Should().BeEquivalentTo(new CatalogCriteria(null, null, []));
        FluentActions.Invoking(() => CatalogSearch.Criteria("invented", null, null))
            .Should().Throw<CatalogFilterException>().Which.Extensions["filter"].Should().Be("catalog");
        FluentActions.Invoking(() => CatalogSearch.Criteria(null, null, ["genomics"]))
            .Should().Throw<CatalogFilterException>().Which.Extensions["filter"].Should().Be("tags");
    }

    [Theory]
    [InlineData("https://example.org/tool", true)]
    [InlineData("https://tools.example.co.uk/a?b=c", true)]
    [InlineData("http://example.org/tool", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,<script>alert(1)</script>", false)]
    [InlineData("https://user:pass@example.org/", false)]
    [InlineData("https://127.0.0.1/", false)]
    [InlineData("https://[::1]/", false)]
    [InlineData("https://localhost/", false)]
    [InlineData("https://intranet/", false)]
    [InlineData("https://metadata.google.internal/", false)]
    [InlineData(" https://example.org/", false)]
    [InlineData("/relative", false)]
    public void Suggestions_AcceptOnlyPublicHttpsWebsites(string url, bool valid) =>
        PublicWebsite.IsSecure(url).Should().Be(valid);

    [Fact]
    public void SuggestionValidator_RequiresEveryField_AndPlainText()
    {
        var validator = new SuggestCatalogItemValidator();
        var valid = new SuggestCatalogItem("sub", "team", "Tool", "https://example.org/", "datasets", "What it does.\nMore.");
        validator.TestValidate(valid).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(valid with { Name = " " }).ShouldHaveValidationErrorFor(c => c.Name);
        validator.TestValidate(valid with { Name = "Line\nbreak" }).ShouldHaveValidationErrorFor(c => c.Name);
        validator.TestValidate(valid with { Name = new string('a', 201) }).ShouldHaveValidationErrorFor(c => c.Name);
        validator.TestValidate(valid with { Url = "http://example.org/" }).ShouldHaveValidationErrorFor(c => c.Url);
        validator.TestValidate(valid with { CatalogId = "invented" }).ShouldHaveValidationErrorFor(c => c.CatalogId);
        validator.TestValidate(valid with { Description = "" }).ShouldHaveValidationErrorFor(c => c.Description);
        validator.TestValidate(valid with { Description = "bell\a" }).ShouldHaveValidationErrorFor(c => c.Description);
        validator.TestValidate(valid with { Description = new string('a', 2001) }).ShouldHaveValidationErrorFor(c => c.Description);
    }

    [Fact]
    public void ApprovalValidator_NeedsTags_AndALicenceForOpenSource()
    {
        var validator = new ApproveCatalogSuggestionValidator();
        var valid = new ApproveCatalogSuggestion("sub", Guid.NewGuid(), "datasets", ["genomics"]);
        validator.TestValidate(valid).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(valid with { Tags = [] }).ShouldHaveValidationErrorFor(c => c.Tags);
        validator.TestValidate(valid with { Tags = ["a", "a"] }).ShouldHaveValidationErrorFor(c => c.Tags);
        validator.TestValidate(valid with { Tags = ["Not A Tag"] }).ShouldHaveValidationErrorFor("Tags[0]");
        validator.TestValidate(valid with { CatalogId = "open-source-software" }).ShouldHaveValidationErrorFor(c => c.License);
        validator.TestValidate(valid with { CatalogId = "open-source-software", License = "MIT" }).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(valid with { Name = " " }).ShouldHaveValidationErrorFor(c => c.Name);
    }

    [Fact]
    public async Task WorkspaceHandlers_CheckTheWorkspaceBeforeReadingOrWriting()
    {
        var store = new Mock<ICatalogStore>(MockBehavior.Strict);
        var suggestions = new Mock<ICatalogSuggestionStore>(MockBehavior.Strict);
        var access = Access(curator: false);

        await FluentActions.Awaiting(() => new QueryCatalogsHandler(access, store.Object).Handle(new QueryCatalogs("outsider", "team"), default))
            .Should().ThrowAsync<RuleException>();
        await FluentActions.Awaiting(() => new GetCatalogItemHandler(access, store.Object).Handle(new GetCatalogItem("outsider", "team", "x"), default))
            .Should().ThrowAsync<RuleException>();
        await FluentActions.Awaiting(() => new SuggestCatalogItemHandler(access, suggestions.Object, TimeProvider.System)
                .Handle(new SuggestCatalogItem("outsider", "team", "Tool", "https://example.org/", "datasets", "x"), default))
            .Should().ThrowAsync<RuleException>();
    }

    [Fact]
    public async Task CurationHandlers_AnswerNotFound_ToAnyoneButACurator()
    {
        var store = new Mock<ICatalogStore>(MockBehavior.Strict);
        var suggestions = new Mock<ICatalogSuggestionStore>(MockBehavior.Strict);
        var access = Access(curator: false);
        var clock = TimeProvider.System;

        foreach (var call in new Func<Task>[]
        {
            () => new ListCatalogSuggestionsHandler(access, suggestions.Object).Handle(new ListCatalogSuggestions("member", CatalogSuggestionStatus.Pending, null, null), default),
            () => new ApproveCatalogSuggestionHandler(access, suggestions.Object, clock)
                .Handle(new ApproveCatalogSuggestion("member", Guid.NewGuid(), "datasets", ["genomics"]), default),
            () => new RejectCatalogSuggestionHandler(access, suggestions.Object, clock).Handle(new RejectCatalogSuggestion("member", Guid.NewGuid()), default),
            () => new SetCatalogItemHiddenHandler(access, store.Object).Handle(new SetCatalogItemHidden("member", "samtools", true), default),
            () => new ListHiddenCatalogItemsHandler(access, store.Object).Handle(new ListHiddenCatalogItems("member"), default)
        })
            await FluentActions.Awaiting(call).Should().ThrowAsync<RuleException>();
    }

    [Fact]
    public void Curators_AreTheConfiguredSubjects()
    {
        var options = Options.Create(new CatalogsOptions { Curators = ["user|curator", ""] });
        var curators = new CatalogCurators(options);
        curators.IsCurator("user|curator").Should().BeTrue();
        curators.IsCurator("user|Curator").Should().BeFalse();
        curators.IsCurator("").Should().BeFalse();
        curators.IsCurator(null).Should().BeFalse();

        var validator = new CatalogsOptionsValidator();
        validator.Validate(null, options.Value).Succeeded.Should().BeTrue("a blank entry is an unset compose variable");
        validator.Validate(null, new CatalogsOptions { Curators = [" user|padded"] }).Failed.Should().BeTrue();
        validator.Validate(null, new CatalogsOptions { Curators = [new string('a', 256)] }).Failed.Should().BeTrue();
        validator.Validate(null, new CatalogsOptions { Curators = Enumerable.Range(0, 101).Select(i => $"user|{i}").ToList() })
            .Failed.Should().BeTrue();
    }

    /// <summary>For someone who isn't in any workspace.</summary>
    private static CatalogAccess Access(bool curator)
    {
        var curators = new Mock<ICatalogCurators>();
        curators.Setup(c => c.IsCurator(It.IsAny<string?>(), It.IsAny<string?>())).Returns(curator);
        var people = new InMemoryPeople();
        return new CatalogAccess(new WorkspaceAccess(people, null!, TimeProvider.System), curators.Object, people);
    }
}
