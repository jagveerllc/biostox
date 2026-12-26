using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Application.Workspaces;
using Biostox.Tests.TestSupport;
using Biostox.Tests.Tools;
using FluentAssertions;
using Jagveer.Platform.Runtime.Keys;
using Jagveer.Platform.Runtime.SignIn;
using ModelContextProtocol.Client;
using Xunit;
using static Biostox.Tests.Mcp.McpClientHelpers;

namespace Biostox.Tests.Mcp;

public sealed class ApiKeyTests
{
    private const string Team = "/api/workspaces/acme";
    private const string Keys = Team + "/api-keys";
    private static readonly object Heart = new { kind = "structure", targetId = "heart" };

    [PostgresFact]
    public async Task A_key_reads_one_workspace_over_HTTP_and_MCP_until_revoked()
    {
        await using var h = await ToolsHarness.CreateAsync();
        var made = await h.Bob.PostAsJsonAsync(Keys, new { name = "Research", scopes = new[] { "read" } });
        made.StatusCode.Should().Be(HttpStatusCode.Created);
        (made.Headers.CacheControl?.NoStore).Should().BeTrue();
        var result = (await made.Content.ReadFromJsonAsync<MadeApiKey>())!;
        result.Secret.Should().StartWith("biostox_key_");
        (result.Key.ExpiresAt - result.Key.CreatedAt).Should().Be(TimeSpan.FromDays(90));
        var id = result.Key.Id;
        (await h.Database.TextAsync("SELECT \"Hash\" FROM \"AgentKeys\"")).Should().Be(SecretTokens.Hash(result.Secret));
        (await h.Bob.GetStringAsync(Keys)).Should().NotContain(result.Secret).And.NotContain(SecretTokens.Hash(result.Secret));

        using var key = h.Factory.With(result.Secret);
        (await key.GetAsync(Team + "/explore/sources")).StatusCode.Should().Be(HttpStatusCode.OK);
        var taxonomy = await key.GetAsync(Team + "/explore/taxonomy");
        taxonomy.StatusCode.Should().Be(HttpStatusCode.OK);
        (taxonomy.Headers.CacheControl?.NoStore).Should().BeTrue();
        (await key.PostAsJsonAsync(Team + "/explore/query", new { })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await key.GetAsync(Team + "/follows")).StatusCode.Should().Be(HttpStatusCode.OK);
        var personal = (await h.Bob.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        personal.Should().NotBe("acme");
        (await key.GetAsync($"/api/workspaces/{personal}/follows")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        foreach (var path in new[] { "/api/workspaces", "/api/me", Keys, Team + "/markets", Team + "/export" })
            (await key.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        foreach (var path in new[] { Keys, Team + "/views", Team + "/new/review", Team + "/follows" })
            (await key.PostAsJsonAsync(path, Heart)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        (await key.DeleteAsync($"{Keys}/{id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await using (var mcp = await ConnectAsync(h.Factory, result.Secret))
        {
            var tools = await mcp.ListToolsAsync();
            tools.Should().Contain(t => t.Name == "get_sources").And.Contain(t => t.Name == "list_programs");
            tools.Should().OnlyContain(t => t.ProtocolTool.Annotations!.ReadOnlyHint == true);
            (await mcp.CallToolAsync("get_sources")).IsError.Should().NotBe(true);
        }

        (await h.Carol.DeleteAsync($"{Keys}/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await h.Alice.DeleteAsync($"{Keys}/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await key.GetAsync(Team + "/follows")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await PostAsync(h.Factory, result.Secret, ToolsList())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [PostgresFact]
    public async Task EvenAnOwnersFollowKey_CannotChangeTheTeamList()
    {
        await using var h = await ToolsHarness.CreateAsync();
        var made = await h.Alice.PostAsJsonAsync(Keys, new { name = "Research", scopes = new[] { "read", "follow" } });
        var result = (await made.Content.ReadFromJsonAsync<MadeApiKey>())!;
        using var key = h.Factory.With(result.Secret);

        var shared = new { kind = "structure", targetId = "heart", team = true };
        (await key.PostAsJsonAsync(Team + "/follows", shared)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await key.PostAsJsonAsync(Team + "/follows/list", new { names = new[] { "heart" }, team = true }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var added = await h.Alice.PostAsJsonAsync(Team + "/follows", shared);
        var id = (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await key.DeleteAsync($"{Team}/follows/{id}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await h.Bob.GetStringAsync(Team + "/follows")).Should().Contain(id.ToString());
    }

    [PostgresFact]
    public async Task A_viewer_can_opt_into_personal_follows_but_not_other_writes_and_expiry_stops_both_protocols()
    {
        await using var h = await ToolsHarness.CreateAsync();
        foreach (var scopes in new[] { new[] { "follow" }, new[] { "read", "write" } })
            (await h.Carol.PostAsJsonAsync(Keys, new { name = "Research", scopes })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await h.Carol.PostAsJsonAsync(Keys, new { name = "Research", scopes = new[] { "read" }, expiresInDays = 366 }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var made = await h.Carol.PostAsJsonAsync(Keys, new { name = "Research", scopes = new[] { "read", "follow" }, expiresInDays = 365 });
        made.StatusCode.Should().Be(HttpStatusCode.Created);
        var result = (await made.Content.ReadFromJsonAsync<MadeApiKey>())!;
        (result.Key.ExpiresAt - result.Key.CreatedAt).Should().Be(TimeSpan.FromDays(365));
        using var key = h.Factory.With(result.Secret);
        var added = await key.PostAsJsonAsync(Team + "/follows", Heart);
        added.StatusCode.Should().Be(HttpStatusCode.OK);
        var follow = (await added.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        (await h.Carol.GetStringAsync(Team + "/follows")).Should().Contain(follow!);
        (await h.Bob.GetStringAsync(Team + "/follows")).Should().NotContain(follow!);
        (await key.DeleteAsync($"{Team}/follows/{follow}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await key.PostAsJsonAsync(Team + "/views", Heart)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await using (var mcp = await ConnectAsync(h.Factory, result.Secret))
        {
            var tools = await mcp.ListToolsAsync();
            tools.Should().Contain(t => t.Name == "follow").And.NotContain(t => t.Name == "review_item" || t.Name == "save_view");
            var call = await mcp.CallToolAsync("follow", new Dictionary<string, object?> { ["kind"] = "structure", ["targetId"] = "heart" });
            call.IsError.Should().NotBe(true, Text(call));
        }
        await h.Database.ExecuteAsync("""
            UPDATE "AgentKeys" SET "CreatedAt" = now() - interval '1 day', "ExpiresAt" = now() - interval '1 second'
            """);
        (await key.GetAsync(Team + "/follows")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await PostAsync(h.Factory, result.Secret, ToolsList())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [PostgresFact]
    public async Task Keys_keep_their_scope_with_MCP_disabled()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(new() { ["Features:mcp"] = "false" }, database: database);
        using var person = factory.SignedIn("Alice");
        var slug = (await person.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        var path = $"/api/workspaces/{slug}";
        var made = await person.PostAsJsonAsync(path + "/api-keys", new { name = "Local", scopes = new[] { "read" } });
        made.StatusCode.Should().Be(HttpStatusCode.Created);
        var result = (await made.Content.ReadFromJsonAsync<MadeApiKey>())!;
        using var key = factory.With(result.Secret);
        (await key.GetAsync(path + "/follows")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await key.GetAsync(path + "/api-keys")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await key.PostAsJsonAsync(path + "/follows", Heart)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await person.DeleteAsync($"{path}/api-keys/{result.Key.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        foreach (var bad in new[] { result.Secret, "biostox_key_short", "unrecognized", SecretTokens.Create(ApiKeyRules.Prefix) })
        {
            using var refused = factory.With(bad);
            (await refused.GetAsync(path + "/follows")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }
}
