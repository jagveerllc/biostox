using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Application.Tools;
using Biostox.Domain.Intelligence;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Jagveer.Platform.Runtime.Tools;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Biostox.Tests.Tools;

/// <summary>
/// The output bounds with answers far larger than the seed has: a result never passes
/// <c>Tools:MaxResultBytes</c>, long text fields are cut to 2,000 characters, a list that doesn't fit is cut and says
/// so, and a cut page's cursor continues after its last shown card.
/// </summary>
public sealed class ToolBoundsTests
{
    private const int Bound = 65536;

    private static ExploreCard Card(int i) => new(
        $"ctg-nct{i:D8}", DevelopmentKind.ClinicalStudy, new string('T', 5000), new DateOnly(2026, 11, 30).AddDays(-i),
        new string('P', 3000), new string('S', 280), ["biopharma"], ["heart"], 1, ["AZN"], false);

    [Fact]
    public async Task A_page_too_large_for_the_bound_is_cut_and_its_cursor_continues_after_the_last_card_shown()
    {
        var mediator = new Mock<IMediator>();
        var cards = Enumerable.Range(0, 25).Select(Card).ToList();
        mediator.Setup(m => m.Send(It.IsAny<QueryExplore>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ExploreResult(900, cards, "server-cursor", null, new ExploreFreshness(null, 0, 0)));
        var (tool, caller, factory) = await ToolAsync("search_developments", mediator);
        await using var _ = factory;

        var result = await tool.InvokeAsync(caller, JsonSerializer.SerializeToElement(new { limit = 25 }), default);

        BiostoxTool<object>.SizeOf(result.Structured, result.Text).Should().BeLessThanOrEqualTo(Bound);
        ToolSchema.FindError(result.Structured, tool.OutputSchema).Should().BeNull();
        var items = result.Structured.GetProperty("items").EnumerateArray().ToList();
        items.Count.Should().BeInRange(1, 24, "not every card fits");
        result.Truncated.Should().BeTrue();
        result.Structured.GetProperty("truncated").GetBoolean().Should().BeTrue();
        items.Should().OnlyContain(i => i.GetProperty("title").GetString()!.Length == ToolText.MaxField);
        var next = ExploreCursor.Parse(result.NextCursor!);
        next.Id.Should().Be(items[^1].GetProperty("id").GetString());
        next.Total.Should().Be(900);
        result.Structured.GetProperty("nextCursor").GetString().Should().Be(result.NextCursor);
        result.Text.Should().StartWith(ToolText.Notice).And.Contain("More follow");
    }

    [Fact]
    public async Task A_development_with_huge_lists_and_facts_is_cut_to_fit_and_says_so()
    {
        var associations = Enumerable.Range(0, 200).Select(i => new DevelopmentAssociationView(
            "heart", "body", "rule", "indication", new string('c', 4000), new string('e', 4000), "title", new string('m', 3000))).ToList();
        var subjects = Enumerable.Range(0, 120).Select(i => new DevelopmentSubjectView($"organization-{i:x16}", new string('n', 2500),
            SubjectKind.Organization, "sponsor")).ToList();
        var facts = JsonSerializer.SerializeToElement(Enumerable.Range(0, 40).ToDictionary(i => $"fact{i}", _ => new string('f', 3000)));
        var page = new DevelopmentPage("ctg-nct00000001", DevelopmentKind.ClinicalStudy, "A study", new DateOnly(2026, 11, 1),
            new string('s', 6000), "https://clinicaltrials.gov/study/NCT00000001", "ClinicalTrials.gov", "Public domain",
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, ["biopharma"], facts, new DevelopmentEvidenceView(new string('v', 9000), "abstract", "summary"),
            associations, subjects, [], [], null, "", Enumerable.Range(0, 6).Select(Card).ToList());
        var mediator = new Mock<IMediator>();
        mediator.Setup(m => m.Send(It.IsAny<GetDevelopment>(), It.IsAny<CancellationToken>())).ReturnsAsync(page);
        var (tool, caller, factory) = await ToolAsync("get_development", mediator);
        await using var _ = factory;

        var result = await tool.InvokeAsync(caller, JsonSerializer.SerializeToElement(new { id = "ctg-nct00000001" }), default);

        BiostoxTool<object>.SizeOf(result.Structured, result.Text).Should().BeLessThanOrEqualTo(Bound);
        ToolSchema.FindError(result.Structured, tool.OutputSchema).Should().BeNull();
        result.Truncated.Should().BeTrue();
        result.Structured.GetProperty("truncated").GetBoolean().Should().BeTrue();
        result.Structured.GetProperty("factsTruncated").GetBoolean().Should().BeTrue();
        JsonSerializer.SerializeToUtf8Bytes(result.Structured.GetProperty("facts")).Length.Should().BeLessThanOrEqualTo(GetDevelopmentTool.MaxFactsBytes);
        result.Structured.GetProperty("associations").GetArrayLength().Should().BeInRange(1, GetDevelopmentTool.MaxListItems);
        result.Structured.GetProperty("summary").GetString()!.Length.Should().Be(ToolText.MaxField);
        result.Structured.GetProperty("evidence").GetProperty("text").GetString()!.Length.Should().Be(ToolText.MaxField);
    }

    [Fact]
    public async Task A_studys_posted_results_have_a_line_of_their_own_after_its_other_facts()
    {
        var facts = JsonSerializer.SerializeToElement(new Dictionary<string, object>
        {
            ["conditions"] = Enumerable.Repeat(new string('c', 300), 20),
            ["results"] = new { primary = 1, outcomes = new[] { new { measure = "Overall survival", rows = new[] { new { values = new[] { "11.3 (8.7 to 15.1)" } } } } } }
        });
        var page = new DevelopmentPage("ctg-nct00000001", DevelopmentKind.ClinicalStudy, "A study", new DateOnly(2026, 11, 1), "", "", "", "",
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [], facts, new DevelopmentEvidenceView("", "", ""), [], [], [], [], null, "", []);
        var mediator = new Mock<IMediator>();
        mediator.Setup(m => m.Send(It.IsAny<GetDevelopment>(), It.IsAny<CancellationToken>())).ReturnsAsync(page);
        var (tool, caller, factory) = await ToolAsync("get_development", mediator);
        await using var _ = factory;

        var result = await tool.InvokeAsync(caller, JsonSerializer.SerializeToElement(new { id = "ctg-nct00000001" }), default);

        var lines = result.Text.Split('\n');
        lines.Single(l => l.StartsWith("Facts: ", StringComparison.Ordinal)).Should().NotContain("Overall survival");
        lines.Single(l => l.StartsWith("Results the sponsor posted", StringComparison.Ordinal)).Should().Contain("11.3 (8.7 to 15.1)");
        result.Structured.GetProperty("facts").GetProperty("results").GetProperty("primary").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task What_a_drugs_label_says_it_is_for_is_given_whole_and_before_the_other_facts()
    {
        var uses = Enumerable.Range(1, 60).Select(i => $"Use {i}: {new string('u', 140)}").Append("for the treatment of patients with breast cancer").ToArray();
        var facts = JsonSerializer.SerializeToElement(new Dictionary<string, object> { ["products"] = new[] { "Keytruda" }, ["indications"] = uses });
        var page = new DevelopmentPage("fda-bla125514", DevelopmentKind.Approval, "Keytruda", new DateOnly(2014, 9, 4), "", "", "", "",
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [], facts, new DevelopmentEvidenceView("", "", ""), [], [], [], [], null, "", []);
        var mediator = new Mock<IMediator>();
        mediator.Setup(m => m.Send(It.IsAny<GetDevelopment>(), It.IsAny<CancellationToken>())).ReturnsAsync(page);
        var (tool, caller, factory) = await ToolAsync("get_development", mediator);
        await using var _ = factory;

        var result = await tool.InvokeAsync(caller, JsonSerializer.SerializeToElement(new { id = "fda-bla125514" }), default);

        result.Text.Should().MatchRegex("(?s)label says it is for: Use 1: .* / for the treatment of patients with breast cancer\n.*Facts: .*Keytruda");
        result.Structured.GetProperty("facts").GetProperty("indications").GetArrayLength().Should().Be(61);
        result.Structured.GetProperty("factsTruncated").GetBoolean().Should().BeFalse();
    }

    /// <summary>The tool, a caller in their Personal workspace, and the API (bound 64 KiB) they run in.</summary>
    private static async Task<(IBiostoxTool Tool, ToolCaller Caller, BiostoxApiFactory Factory)> ToolAsync(string name, Mock<IMediator> mediator)
    {
        var factory = new BiostoxApiFactory(new Dictionary<string, string?> { ["Tools:MaxResultBytes"] = Bound.ToString() },
            services => services.AddScoped(_ => mediator.Object));
        await factory.SignInAsync("Ada");
        var user = factory.People.Users.Single();
        var workspace = factory.People.Workspaces.Single();
        var scope = factory.Services.CreateScope();
        var tool = scope.ServiceProvider.GetRequiredService<IToolRegistry>().Find(name)!;
        return (tool, new ToolCaller(user.Sub, user.Id, workspace.Id, workspace.Slug, ToolScope.Read, ToolClient.ApiKey, null), factory);
    }
}
