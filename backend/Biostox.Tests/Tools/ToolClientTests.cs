using Biostox.Application.Tools;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Tools;

/// <summary>
/// A tool runs only for the clients that list it: the assistant gets the Read tools (public data,
/// and the person's own follows, New and the workspace's saved views), and asking for any other by name is
/// <c>not-found</c>, whatever its scopes; MCP gets them all. Needs <c>BIOSTOX_TEST_POSTGRES</c>.
/// </summary>
public sealed class ToolClientTests
{
    public static TheoryData<string, object> McpOnly => new()
    {
        { "follow", new { kind = "structure", targetId = "heart" } },
        { "unfollow", new { id = Guid.NewGuid() } }
    };

    [PostgresFact]
    public async Task The_assistant_reaches_only_its_tools_and_MCP_reaches_them_all()
    {
        await using var h = await ToolsHarness.CreateAsync();
        var assistant = await h.CallerAsync("user|bob", ToolsHarness.All, client: ToolClient.Assistant);
        var mcp = await h.CallerAsync("user|bob", ToolsHarness.All);

        foreach (var (tool, input) in McpOnly.Select(row => ((string)row[0], row[1])))
            (await h.RefusedAsync(assistant, tool, input, ToolErrors.NotFound)).Message.Should().Be($"There is no tool {tool}.");
        (await h.CallAsync(mcp, "list_follows")).Structured.GetProperty("total").GetInt32().Should().Be(0, "the assistant's follow never ran");

        (await h.CallAsync(assistant, "search_developments", new { since = "all", limit = 1 })).Structured.GetProperty("total").GetInt32()
            .Should().Be(437);
        await h.CallAsync(mcp, "whats_new");
        await h.CallAsync(mcp, "list_saved_views");
        await h.CallAsync(mcp, "follow", new { kind = "structure", targetId = "heart" });
        (await h.CallAsync(mcp, "list_follows")).Structured.GetProperty("total").GetInt32().Should().Be(1);

        // The assistant reads the same person's follows, New and the workspace's saved views; reading New marks nothing seen.
        var follows = (await h.CallAsync(assistant, "list_follows")).Structured;
        follows.GetProperty("total").GetInt32().Should().Be(1);
        follows.GetProperty("follows")[0].GetProperty("targetId").GetString().Should().Be("heart");
        (await h.CallAsync(assistant, "list_saved_views")).Structured.GetProperty("total").GetInt32().Should().Be(0);
        var seen = (await h.CallAsync(mcp, "whats_new")).Structured.GetProperty("seenUpTo");
        await h.CallAsync(assistant, "whats_new");
        (await h.CallAsync(mcp, "whats_new")).Structured.GetProperty("seenUpTo").ToString().Should().Be(seen.ToString());
    }
}
