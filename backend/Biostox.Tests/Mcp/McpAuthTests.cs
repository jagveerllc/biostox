using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Application.Tools;
using Biostox.Application.Workspaces;
using Biostox.Tests.TestSupport;
using Biostox.Tests.Tools;
using FluentAssertions;
using Jagveer.Platform.Runtime.SignIn;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using Xunit;
using static Biostox.Tests.Mcp.McpClientHelpers;

namespace Biostox.Tests.Mcp;

/// <summary>
/// Who gets through <c>/mcp</c>, on PostgreSQL: a key made through the API opens an MCP session over HTTP, and is
/// checked again on every request (revoked, expired, removed member, deleted team, a plan without agents or Biostox);
/// bodies are at most 1 MiB; and no log line holds a key. The shared packages test the rest of how agents are let in.
/// Needs <c>BIOSTOX_TEST_POSTGRES</c>.
/// </summary>
public sealed class McpAuthTests
{
    [PostgresFact]
    public async Task A_token_made_through_the_api_lists_and_calls_tools_over_http_and_a_revoke_stops_it()
    {
        await using var h = await ToolsHarness.CreateAsync();
        var made = await h.Bob.PostAsJsonAsync("/api/workspaces/acme/api-keys", new { name = "  Claude Code ", scopes = new[] { "follow", "read" } });
        made.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await made.Content.ReadFromJsonAsync<JsonElement>();
        var token = body.GetProperty("secret").GetString()!;
        token.Should().MatchRegex("^biostox_key_[A-Za-z0-9_-]{43}$");
        var view = body.GetProperty("key");
        view.GetProperty("name").GetString().Should().Be("Claude Code");
        view.GetProperty("prefix").GetString().Should().Be(token[..18]);
        view.GetProperty("scopes").EnumerateArray().Select(s => s.GetString()).Should().Equal("read", "follow");
        view.GetProperty("expiresAt").GetDateTime().Should().BeCloseTo(DateTime.UtcNow.AddDays(90), TimeSpan.FromMinutes(1));
        view.GetProperty("lastUsedAt").ValueKind.Should().Be(JsonValueKind.Null);

        await using (var client = await ConnectAsync(h.Factory, token))
        {
            client.ServerInfo!.Name.Should().Be("biostox");
            client.ServerInfo.Icons!.First().Source.Should().StartWith("data:image/jpeg;base64,", "Claude shows only an icon that comes with the answer");
            var tools = await client.ListToolsAsync();
            tools.Select(t => t.Name).Should().Equal(
                "search_developments", "get_development", "list_structures", "search_subjects", "landscape", "research_funding", "quarter_review", "trials_near", "list_places", "list_companies",
                "get_company", "upcoming_readouts", "search_catalog", "get_catalog_item", "whats_new", "list_follows", "follow", "unfollow", "list_saved_views", "get_sources",
                "list_programs", "get_program", "explore_metrics", "compare_companies", "today", "export_research");
            tools.Single(t => t.Name == "follow").ProtocolTool.Annotations!.ReadOnlyHint.Should().BeFalse();
            tools.Single(t => t.Name == "search_developments").ProtocolTool.Annotations!.ReadOnlyHint.Should().BeTrue();

            var search = await client.CallToolAsync("search_developments", new Dictionary<string, object?> { ["since"] = "all", ["limit"] = 3 });
            search.IsError.Should().NotBe(true, Text(search));
            search.StructuredContent!.Value.GetProperty("total").GetInt32().Should().Be(437);
            Text(search).Should().StartWith(ToolText.Notice);

            var follow = await client.CallToolAsync("follow", new Dictionary<string, object?> { ["kind"] = "structure", ["targetId"] = "heart" });
            follow.IsError.Should().NotBe(true, Text(follow));
            (await h.Bob.GetFromJsonAsync<JsonElement>("/api/workspaces/acme/follows")).EnumerateArray()
                .Should().ContainSingle(f => f.GetProperty("targetId").GetString() == "heart", "the agent followed as Bob");

            var refused = await client.CallToolAsync("get_development", new Dictionary<string, object?> { ["id"] = "nope" });
            refused.IsError.Should().BeTrue();
            Text(refused).Should().StartWith("not-found: ");
        }

        (await h.Database.TextAsync("SELECT \"LastUsedAt\"::text FROM \"AgentKeys\"")).Should().NotBeNullOrEmpty();
        var id = view.GetProperty("id").GetString();
        var revoked = await h.Bob.DeleteAsync($"/api/workspaces/acme/api-keys/{id}");
        revoked.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var after = await PostAsync(h.Factory, token, ToolsList());
        after.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Challenge(after).Should().Contain("error=\"invalid_token\"");
        (await KeysAsync(h.Bob)).Should().BeEmpty();
    }

    [PostgresFact]
    public async Task Missing_bad_or_foreign_credentials_are_401_with_a_bearer_challenge()
    {
        await using var h = await ToolsHarness.CreateAsync();
        var none = await PostAsync(h.Factory, null, Initialize());
        none.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Challenge(none).Should().StartWith("Bearer ").And.Contain("resource_metadata");

        foreach (var bad in new[] { "biostox_key_short", SecretTokens.Create(ApiKeyRules.Prefix), "not-a-token", "biostox_key_" + new string('A', 42) + "!" })
        {
            var response = await PostAsync(h.Factory, bad, Initialize());
            response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, bad);
            Challenge(response).Should().StartWith("Bearer ").And.Contain("error=\"invalid_token\"");
        }

        // The SPA's own access token never opens /mcp.
        (await PostAsync(h.Factory, h.Factory.Accounts.Token("Bob", ClaimWorkspace.Claim(ClaimWorkspace.Team())), Initialize())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [PostgresFact]
    public async Task Losing_membership_or_the_workspace_stops_a_token_at_once_and_rejoining_doesnt_revive_it()
    {
        await using var h = await ToolsHarness.CreateAsync();
        var token = await TokenAsync(h.Carol, "acme", ["read"]);
        (await PostAsync(h.Factory, token, ToolsList())).StatusCode.Should().Be(HttpStatusCode.OK);

        await MadeEarlierAsync(h);
        await h.Factory.SignInAsync("Carol");
        (await PostAsync(h.Factory, token, ToolsList())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Back in the team, Carol makes new tokens; the old one stays refused.
        var carol = await h.Factory.SignInAsync("Carol", ClaimWorkspace.Team("viewer"));
        (await PostAsync(h.Factory, token, ToolsList())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var fresh = await TokenAsync(carol, "acme", ["read"], "After rejoining");
        (await PostAsync(h.Factory, fresh, ToolsList())).StatusCode.Should().Be(HttpStatusCode.OK);

        var owners = await TokenAsync(h.Alice, "acme", ["read"]);
        (await PostAsync(h.Factory, owners, ToolsList())).StatusCode.Should().Be(HttpStatusCode.OK);
        await h.DeleteTeamAsync();
        (await PostAsync(h.Factory, owners, ToolsList())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await PostAsync(h.Factory, fresh, ToolsList())).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task A_key_follows_the_plan_and_the_team_without_its_person_signing_in()
    {
        await using var h = await ToolsHarness.CreateAsync();
        var token = await TokenAsync(h.Bob, "acme", ["read"]);
        await TokenAsync(h.Bob, "acme", ["read"], "Spare");
        (await UseAsync()).StatusCode.Should().Be(HttpStatusCode.OK);

        Now(ClaimWorkspace.Team() with { Features = [], Revision = 2 });
        var lost = await UseAsync();
        lost.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        (await TypeAsync(lost)).Should().Be("feature-not-included");
        // Bob still sees and revokes keys, and makes no new ones.
        var spare = (await KeysAsync(h.Bob)).Single(t => t.GetProperty("name").GetString() == "Spare").GetProperty("id").GetString();
        (await h.Bob.DeleteAsync($"/api/workspaces/acme/api-keys/{spare}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var refused = await h.Bob.PostAsJsonAsync("/api/workspaces/acme/api-keys", new { name = "More", scopes = new[] { "read" } });
        refused.StatusCode.Should().Be(HttpStatusCode.PaymentRequired);
        (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("feature").GetString().Should().Be("agents");

        Now(ClaimWorkspace.Team() with { Product = "another", Revision = 3 });
        var excluded = await UseAsync();
        excluded.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await TypeAsync(excluded)).Should().Be("product-not-included");

        Now(ClaimWorkspace.Team() with { Revision = 4 });
        (await UseAsync()).StatusCode.Should().Be(HttpStatusCode.OK);

        await MadeEarlierAsync(h);
        Now();
        (await UseAsync()).StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.NotFound);
        (await h.Database.ScalarAsync("""SELECT count(*) FROM "AgentKeys" """)).Should().Be(0, "leaving the team ends its keys");

        Task<HttpResponseMessage> UseAsync() => PostAsync(h.Factory, token, ToolsList());

        // What Accounts says about Bob from now on, asked at the next use of the key.
        void Now(params ClaimWorkspace[] teams)
        {
            h.Factory.Accounts.Token("Bob", ClaimWorkspace.Claim([ClaimWorkspace.Personal("Bob"), .. teams]));
            h.Factory.ForgetAnswers();
        }
    }

    /// <summary>Accounts dates its answers in whole seconds, and only an answer from after a key was made can end the key.</summary>
    private static Task MadeEarlierAsync(ToolsHarness h) =>
        h.Database.ExecuteAsync("""UPDATE "AgentKeys" SET "CreatedAt" = "CreatedAt" - interval '1 minute' """);

    private static async Task<List<JsonElement>> KeysAsync(HttpClient client, string slug = "acme") =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/workspaces/{slug}/api-keys")).GetProperty("items").EnumerateArray()];

    private static async Task<string?> TypeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString();

    [PostgresFact]
    public async Task Token_routes_follow_the_roles_table_and_stay_in_their_workspace()
    {
        await using var h = await ToolsHarness.CreateAsync();
        // Every role may make a token with both scopes (following is personal).
        var viewers = await TokenAsync(h.Carol, "acme", ["read", "follow"]);
        await TokenAsync(h.Bob, "acme", ["read"], "Bob's");
        await TokenAsync(h.Alice, "acme", ["read"], "Alice's");

        // Members see their own; Owners and Admins everyone's.
        (await KeysAsync(h.Bob))
            .Select(t => t.GetProperty("name").GetString()).Should().Equal("Bob's");
        var all = await KeysAsync(h.Alice);
        all.Select(t => t.GetProperty("name").GetString()).Should().Equal("Alice's", "Bob's", "Claude");
        all.Select(t => t.GetProperty("owner").GetString()).Should().Equal("Alice", "Bob", "Carol");
        var carolsId = all.Single(t => t.GetProperty("name").GetString() == "Claude").GetProperty("id").GetString();

        // Someone else's token is not found for a Member, and revocable by an Owner.
        (await h.Bob.DeleteAsync($"/api/workspaces/acme/api-keys/{carolsId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await PostAsync(h.Factory, viewers, ToolsList())).StatusCode.Should().Be(HttpStatusCode.OK);
        (await h.Alice.DeleteAsync($"/api/workspaces/acme/api-keys/{carolsId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await h.Alice.DeleteAsync($"/api/workspaces/acme/api-keys/{carolsId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await PostAsync(h.Factory, viewers, ToolsList())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Outside the workspace, nothing exists; a token of another workspace isn't found here.
        var personal = await h.PersonalSlugAsync(h.Alice);
        var alicesPersonal = await TokenAsync(h.Alice, personal, ["read", "follow"], "Personal");
        var personalId = (await KeysAsync(h.Alice, personal))[0].GetProperty("id").GetString();
        (await h.Alice.DeleteAsync($"/api/workspaces/acme/api-keys/{personalId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        foreach (var response in new[]
                 {
                     await h.Eve.GetAsync("/api/workspaces/acme/api-keys"),
                     await h.Eve.PostAsJsonAsync("/api/workspaces/acme/api-keys", new { name = "Mine", scopes = new[] { "read" } }),
                     await h.Eve.DeleteAsync($"/api/workspaces/acme/api-keys/{carolsId}"),
                     await h.Bob.GetAsync($"/api/workspaces/{personal}/api-keys")
                 })
            response.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // A token only ever acts in its own workspace.
        await using (var client = await ConnectAsync(h.Factory, alicesPersonal))
        {
            var followed = await client.CallToolAsync("follow", new Dictionary<string, object?> { ["kind"] = "structure", ["targetId"] = "lungs" });
            followed.IsError.Should().NotBe(true, Text(followed));
        }
        (await h.Alice.GetFromJsonAsync<JsonElement>("/api/workspaces/acme/follows")).GetArrayLength().Should().Be(0);
        (await h.Alice.GetFromJsonAsync<JsonElement>($"/api/workspaces/{personal}/follows")).GetArrayLength().Should().Be(1);
    }

    [PostgresFact]
    public async Task A_small_per_token_limit_answers_429_on_the_next_call()
    {
        await using var h = await ToolsHarness.CreateAsync(new() { ["RateLimits:Agent"] = "2" });
        var token = await TokenAsync(h.Bob, "acme", ["read"]);
        (await PostAsync(h.Factory, token, ToolsList(1))).StatusCode.Should().Be(HttpStatusCode.OK);
        var call = await PostAsync(h.Factory, token, ToolsCall("search_developments", new { since = "all", limit = 1 }));
        call.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadMessageAsync(call)).GetProperty("result").GetProperty("structuredContent").GetProperty("total").GetInt32().Should().Be(437);
        var over = await PostAsync(h.Factory, token, ToolsList(3));
        over.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        over.Headers.Contains("Retry-After").Should().BeTrue();
    }

    [PostgresFact]
    public async Task No_log_line_holds_a_token_its_hash_or_a_sign_in_id()
    {
        var logs = new CapturingLogs();
        await using var h = await ToolsHarness.CreateAsync(new() { ["Logging:LogLevel:Default"] = "Trace" },
            services => services.AddSingleton<ILoggerProvider>(logs));
        var token = await TokenAsync(h.Bob, "acme", ["read"]);
        await using (var client = await ConnectAsync(h.Factory, token))
            await client.CallToolAsync("search_developments", new Dictionary<string, object?> { ["since"] = "all", ["limit"] = 1 });
        var api = h.Factory.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await api.GetAsync("/api/workspaces");
        var id = (await KeysAsync(h.Bob))[0].GetProperty("id").GetString();
        await h.Bob.DeleteAsync($"/api/workspaces/acme/api-keys/{id}");
        await PostAsync(h.Factory, token, Initialize());

        var lines = logs.Lines();
        lines.Should().Contain(l => l.Contains("Tool search_developments"), "the tool layer logs the call");
        var secret = token[ApiKeyRules.Prefix.Length..];
        lines.Should().NotContain(l => l.Contains(secret), "the token is never logged");
        lines.Should().NotContain(l => l.Contains(SecretTokens.Hash(token)), "nor its hash");
        lines.Where(l => l.StartsWith("Biostox.", StringComparison.Ordinal)).Should().NotContain(l => l.Contains("user|") || l.Contains("@example"),
                "a sign-in id is the same in every app and outlives a deleted account, so logs carry Biostox's own user id");
    }

    [Fact]
    public async Task Mcp_can_be_off()
    {
        await using var off = new BiostoxApiFactory(new() { ["Features:mcp"] = "false" });

        (await PostAsync(off, null, Initialize())).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
