using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;
using static Biostox.Tests.Mcp.McpClientHelpers;

namespace Biostox.Tests.Mcp;

/// <summary>What an assistant that was connected in Accounts can do (docs/agents.md). Needs <c>BIOSTOX_TEST_POSTGRES</c>.</summary>
public sealed class ConnectorTests
{
    private const string All = "biostox.read biostox.follow biostox.views";
    private static readonly string Token = "jgmcp_" + new string('a', 43);

    /// <summary>Ada, who connected an assistant to the team with these permissions and has opened Biostox before.</summary>
    private static async Task<BiostoxApiFactory> ConnectedAsync(TemporaryDatabase db, string scopes = All, string role = "member")
    {
        var team = ClaimWorkspace.Team(role);
        var factory = new BiostoxApiFactory(new() { ["Finnhub:ApiKey"] = "example-only" }, database: db);
        factory.Accounts.Connection = (scopes, team);
        await factory.SignInAsync("Ada", team);
        return factory;
    }

    private static async Task<JsonElement> RpcAsync(BiostoxApiFactory factory, object message, string? token = null)
    {
        var response = await PostAsync(factory, token ?? Token, message);
        response.EnsureSuccessStatusCode();
        return await ReadMessageAsync(response);
    }

    private static async Task<JsonElement> CallAsync(BiostoxApiFactory factory, string name, object? arguments = null, string? token = null)
    {
        var message = await RpcAsync(factory, ToolsCall(name, arguments ?? new { }), token);
        var result = message.GetProperty("result");
        result.TryGetProperty("structuredContent", out var data).Should().BeTrue($"{name} failed: {result}");
        return data;
    }

    private static async Task<Dictionary<string, JsonElement>> ToolsAsync(BiostoxApiFactory factory, string? token = null)
    {
        var result = await RpcAsync(factory, ToolsList(), token);
        return result.GetProperty("result").GetProperty("tools").EnumerateArray().ToDictionary(x => x.GetProperty("name").GetString()!);
    }

    [PostgresFact]
    public async Task A_connection_works_before_its_person_ever_opened_Biostox_and_needs_the_plan()
    {
        await using var db = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: db);
        factory.Accounts.Connection = ("biostox.read", ClaimWorkspace.Team());
        // Accounts knows them, and nobody ever sent their token here.
        factory.SignedIn("Ada", ClaimWorkspace.Team());
        (await PostAsync(factory, Token, ToolsList())).StatusCode.Should().Be(HttpStatusCode.OK);
        (await db.TextAsync("""SELECT "Name" FROM "Users" """)).Should().BeEmpty("only their first visit says it");

        await factory.SignInAsync("Ada", ClaimWorkspace.Team());
        (await db.TextAsync("""SELECT "Name" FROM "Users" """)).Should().Be("Ada");
        (await PostAsync(factory, Token, ToolsList())).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.With(Token).GetAsync("/api/workspaces")).StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);

        await factory.SignInAsync("Ada", ClaimWorkspace.Team() with { Features = [], Revision = 2 });
        factory.Accounts.Connection = ("biostox.read", ClaimWorkspace.Team() with { Features = [], Revision = 2 });
        (await PostAsync(factory, Token, ToolsList())).StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
    }

    [PostgresFact]
    public async Task Research_tools_return_provenance_without_price_feeds_for_account_connections_and_API_keys()
    {
        await using var db = TemporaryDatabase.Create();
        await using var factory = await ConnectedAsync(db, "biostox.read");
        await db.ExecuteAsync("""
            INSERT INTO "MarketQuotes" ("Symbol", "Price", "Change", "ChangePercent", "Currency", "AsOf", "Provider", "RefreshedAt")
            VALUES ('ABBV', 228.5, 1.25, 0.55, 'USD', now(), 'Finnhub', now())
            """);
        var key = await TokenAsync(factory.SignedIn("Ada", ClaimWorkspace.Team()), "acme", ["read"]);
        (await ToolsAsync(factory, key)).Should().HaveCount(24).And.ContainKey("today").And.NotContainKey("follow");
        var keyCompany = await CallAsync(factory, "get_company", new { company = "ABBV" }, key);
        keyCompany.GetProperty("company").GetProperty("quote").ValueKind.Should().Be(JsonValueKind.Null);
        var tools = await ToolsAsync(factory);
        tools.Should().HaveCount(24).And.NotContainKey("save_view").And.NotContainKey("follow");
        var metrics = tools["explore_metrics"];
        metrics.GetProperty("_meta").GetProperty("securitySchemes")[0].GetProperty("scopes")[0].GetString().Should().Be("biostox.read");
        var uri = metrics.GetProperty("_meta").GetProperty("ui").GetProperty("resourceUri").GetString();
        var read = new { jsonrpc = "2.0", id = 5, method = "resources/read", @params = new { uri } };
        var html = (await RpcAsync(factory, read)).GetProperty("result").GetProperty("contents")[0];
        html.GetProperty("text").GetString().Should().Contain("ui/initialize").And.Contain("const origin = 'https://bio.example.com';")
            .And.NotContain("__APP_ORIGIN__").And.NotContain("innerHTML");
        (await RpcAsync(factory, read, key)).TryGetProperty("error", out _).Should().BeTrue();
        (await RpcAsync(factory, ToolsCall("save_view", new { }))).TryGetProperty("error", out _).Should().BeTrue();
        (await RpcAsync(factory, ToolsCall("today", new { workspace = "ada" }))).GetProperty("result").GetProperty("isError").GetBoolean().Should().BeTrue();
        var company = await RpcAsync(factory, ToolsCall("get_company", new { company = "ABBV" }));
        company.GetRawText().Should().NotContain("228.5");
        (await CallAsync(factory, "list_companies")).GetProperty("companies").EnumerateArray()
            .Should().OnlyContain(c => c.GetProperty("quote").ValueKind == JsonValueKind.Null);
        var comparison = await CallAsync(factory, "compare_companies", new { symbols = new[] { "ABBV", "abbv" } });
        comparison.GetProperty("companies").GetArrayLength().Should().Be(1);
        var programs = await CallAsync(factory, "list_programs");
        var program = await CallAsync(factory, "get_program", new { id = programs.GetProperty("programs")[0].GetProperty("id").GetString() });
        program.GetProperty("references")[0].GetProperty("url").GetString().Should().StartWith("https://");
        var network = await CallAsync(factory, "explore_metrics", new { lens = "network", filters = new { since = "all" } });
        var labels = network.GetProperty("values").EnumerateArray().ToList();
        labels.Should().NotBeEmpty().And.OnlyContain(x => x.GetProperty("label").GetString() != x.GetProperty("key").GetString());
        var summary = await CallAsync(factory, "explore_metrics", new { lens = "body" });
        summary.GetProperty("summary").GetProperty("activity").GetInt32().Should().BePositive();
        var production = await CallAsync(factory, "explore_metrics", new { lens = "bioprocess" });
        production.GetProperty("appUrl").GetString().Should().Contain("lens=production");
        var export = await CallAsync(factory, "export_research", new { limit = 2, filters = new { since = "all" } });
        export.GetProperty("csv").GetString().Should().Contain("source_url").And.Contain("https://bio.example.com/w/acme/d/");
        export.GetProperty("rows").GetInt32().Should().Be(2);
        export.GetProperty("appUrl").GetString().Should().EndWith("/w/acme/explore?lens=network", "it lists every match");
        export.GetProperty("truncated").GetBoolean().Should().BeTrue();
    }

    [PostgresFact]
    public async Task Personal_updates_and_explicitly_shared_team_views_cannot_cross_the_grant()
    {
        await using var db = TemporaryDatabase.Create();
        await using var factory = await ConnectedAsync(db);
        (await ToolsAsync(factory)).Should().HaveCount(28);
        var view = new { name = "Heart studies", lens = "body", filters = new { structure = "heart" }, shareWithTeam = false };
        var denied = await RpcAsync(factory, ToolsCall("save_view", view));
        denied.GetProperty("result").GetProperty("isError").GetBoolean().Should().BeTrue();
        var shared = await CallAsync(factory, "save_view", view with { shareWithTeam = true });
        shared.GetProperty("sharedWithTeam").GetBoolean().Should().BeTrue();
        shared.GetProperty("appUrl").GetString().Should().Contain("/w/acme/explore?").And.Contain("structure=heart");
        factory.Accounts.Connection = (All, ClaimWorkspace.Personal("Ada"));
        (await CallAsync(factory, "list_saved_views")).GetProperty("total").GetInt32().Should().Be(0);
        var personal = await CallAsync(factory, "save_view", new { name = "Production", lens = "bioprocess", shareWithTeam = false });
        personal.GetProperty("sharedWithTeam").GetBoolean().Should().BeFalse();
        personal.GetProperty("query").GetProperty("lens").GetString().Should().Be("production");
        factory.Accounts.Connection = (All, ClaimWorkspace.Team());
        (await CallAsync(factory, "list_saved_views")).GetProperty("total").GetInt32().Should().Be(1);
    }

    [PostgresFact]
    public async Task Viewer_can_change_personal_follows_and_review_one_item_but_never_share_views()
    {
        await using var db = TemporaryDatabase.Create();
        await using var factory = await ConnectedAsync(db, role: "viewer");
        var tools = await ToolsAsync(factory);
        tools.Should().HaveCount(27).And.ContainKey("follow").And.NotContainKey("save_view");
        (await RpcAsync(factory, ToolsCall("save_view", new { }))).TryGetProperty("error", out _).Should().BeTrue();
        await CallAsync(factory, "follow", new { kind = "structure", targetId = "heart" });
        await db.ExecuteAsync("""UPDATE "Developments" SET "FirstSeenAt" = now() - interval '1 hour', "IsBackfill" = false""");
        var today = await CallAsync(factory, "today");
        var first = today.GetProperty("updates")[0];
        (await CallAsync(factory, "today")).GetProperty("updates")[0].GetProperty("id").GetString().Should().Be(first.GetProperty("id").GetString());
        await CallAsync(factory, "review_item", new { id = first.GetProperty("id"), kind = first.GetProperty("kind"), upTo = first.GetProperty("upTo") });
        (await CallAsync(factory, "today")).GetProperty("updates").EnumerateArray().Should().NotContain(x =>
            x.GetProperty("id").GetString() == first.GetProperty("id").GetString());
    }
}
