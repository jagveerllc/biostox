using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Biostox.Api.Endpoints;
using Biostox.Application.Catalogs;
using Biostox.Application.Explore.Names;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.TestSupport;
using Jagveer.Platform.Contracts;
using Jagveer.Platform.Contracts.Problems;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Biostox.Tests.Catalogs;

public sealed class AdministrationCurationTests
{
    private const string Root = "/internal/administration/v1/";
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);
    private string digest = "";

    private Dictionary<string, string?> Settings() => new()
    {
        ["Administration:Enabled"] = "true", ["Administration:SigningKey"] = Convert.ToBase64String(key),
        ["Administration:Subjects:0"] = "user|ada", ["Catalogs:Curators:0"] = "user|bob"
    };

    private HttpRequestMessage Request(string path, string capability, string subject = "user|ada",
        byte[]? payload = null, Guid? id = null, string? pin = null, string audience = "administration:biostox")
    {
        var now = DateTime.UtcNow;
        var claims = new Dictionary<string, object>
        {
            ["sub"] = subject, ["azp"] = "administration", ["instance"] = "biostox", ["capability"] = capability,
            ["manifest_sha256"] = pin ?? digest, ["jti"] = Guid.NewGuid().ToString("D")
        };
        var request = new HttpRequestMessage(payload == null ? HttpMethod.Get : HttpMethod.Post, Root + path);
        if (payload != null)
        {
            claims["body_sha256"] = Convert.ToHexStringLower(SHA256.HashData(payload));
            claims["request_id"] = id!.Value.ToString("D");
            request.Content = new ByteArrayContent(payload) { Headers = { ContentType = new("application/json") } };
        }
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "administration", Audience = audience, IssuedAt = now, NotBefore = now, Expires = now.AddSeconds(45),
            Claims = claims, SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256)
        });
        request.Headers.Authorization = new("Bearer", token);
        return request;
    }

    private async Task<ListPage<CurationItem>> List(HttpClient client, string resource, string suffix = "")
    {
        var response = await client.SendAsync(Request("resources/" + resource + suffix, resource + ".read"));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ListPage<CurationItem>>())!;
    }

    private HttpRequestMessage Edit(string resource, CurationItem item, string action, Guid requestId, object? values = null,
        string? reason = null) => Request($"resources/{resource}/actions/{action}", resource + "." + action,
        payload: JsonSerializer.SerializeToUtf8Bytes(new { itemId = item.Id, revision = item.Revision, requestId, values,
            reason = reason ?? (ApplyCuration.NeedsReason(action) ? "Editorial review" : "") }),
        id: requestId);

    [Fact]
    public async Task Disabled_and_invalid_installations_do_not_expose_curation()
    {
        await using var local = new BiostoxApiFactory();
        Assert.Equal(HttpStatusCode.NotFound, (await local.CreateClient().GetAsync(Root + "manifest")).StatusCode);
        foreach (var setting in new[] { "SigningKey", "Subjects:0" })
        {
            var settings = Settings();
            settings["Administration:" + setting] = "";
            await using var invalid = new BiostoxApiFactory(settings);
            var error = Assert.ThrowsAny<Exception>(() => invalid.CreateClient());
            Assert.Contains("Administration:", error.ToString());
        }
    }

    [PostgresFact]
    public async Task Delegation_removes_local_curation_preserving_submissions_validation_and_replay()
    {
        await using var database = TemporaryDatabase.Create();
        var probe = new CapabilityProbe();
        await using var factory = new BiostoxApiFactory(Settings(), services => services.AddSingleton<IStartupFilter>(probe), database);
        var curator = await factory.SignInAsync("Ada");
        // No bare subject grants operator privileges through other handlers or service scopes.
        await using (var local = factory.Services.CreateAsyncScope())
        {
            var curators = local.ServiceProvider.GetRequiredService<ICatalogCurators>();
            Assert.Empty(local.ServiceProvider.GetRequiredService<IOptions<CatalogsOptions>>().Value.Curators);
            Assert.False(curators.IsCurator("user|ada"));
            Assert.False(curators.IsCurator("user|bob"));
            var access = local.ServiceProvider.GetRequiredService<CatalogAccess>();
            await Assert.ThrowsAsync<RuleException>(() => access.RequireCuratorAsync("user|ada", "catalog.hide", CancellationToken.None));
        }
        Assert.DoesNotContain(factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
            e => e.RoutePattern.RawText?.StartsWith("/api/curation", StringComparison.Ordinal) == true);
        var member = await factory.SignInAsync("Bob");
        using var client = factory.CreateClient();
        foreach (var visitor in new[] { member, curator })
        {
            Assert.False((await visitor.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("catalogCurator").GetBoolean());
            Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/api/curation/suggestions")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await visitor.PostAsync("/api/curation/items/samtools/hide", null)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await curator.GetAsync(Root + "manifest")).StatusCode);
        var browser = Request("manifest", "manifest");
        browser.Headers.Add("Origin", "https://console.example.test");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(browser)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Request("manifest", "manifest", audience: "administration:other"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request("manifest", "manifest", subject:"user|bob"))).StatusCode);
        var manifest = await client.SendAsync(Request("manifest", "manifest"));
        manifest.EnsureSuccessStatusCode();
        var bytes = await manifest.Content.ReadAsByteArrayAsync();
        Assert.Equal(AdministrationEndpoints.Manifest("biostox"), bytes);
        digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        await List(client, "catalog");
        Assert.Equal(["manifest", "catalog.read"], probe.Checked);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request("resources/catalog", "catalog.read", pin:"old"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request("resources/catalog", "matches.read"))).StatusCode);

        var workspace = (await member.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        var root = $"/api/workspaces/{workspace}/catalogs";
        foreach (var name in new[] { "alpha", "beta" })
            (await member.PostAsJsonAsync(root + "/suggestions", new
            {
                name, url = $"https://{name}.example.test", catalogId = "datasets", description = "Example description."
            })).EnsureSuccessStatusCode();
        var pending = await List(client, "suggestions", "?view=waiting");
        Assert.Equal(2, pending.Items.Count);
        Assert.DoesNotContain("user|bob", JsonSerializer.Serialize(pending));
        var row = pending.Items[0];
        var form = new { name = "First tool", catalogId = "open-source-software", tags = "graphics,data",
            organization = "Example", license = "", description = "Updated" };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Edit("suggestions", row, "approve", Guid.NewGuid(), form))).StatusCode);
        var valid = form with { license = "MIT" };
        var id = Guid.NewGuid();
        var tampered = Edit("suggestions", row, "approve", id, valid);
        tampered.Content = JsonContent.Create(new { });
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(tampered)).StatusCode);
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => client.SendAsync(Edit("suggestions", row, "approve", id, valid))));
        Assert.All(results, result => Assert.Equal(HttpStatusCode.OK, result.StatusCode));
        Assert.Equal(await results[0].Content.ReadAsStringAsync(), await results[1].Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(Edit("suggestions", row, "approve", id, valid, "Altered"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Edit("suggestions", pending.Items[1], "reject", Guid.NewGuid(), reason: " "))).StatusCode);
        (await client.SendAsync(Edit("suggestions", pending.Items[1], "reject", Guid.NewGuid()))).EnsureSuccessStatusCode();
        Assert.Empty((await List(client, "suggestions", "?view=waiting")).Items);
        Assert.Equal(2, (await List(client, "suggestions", "?view=decided")).Items.Count);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.SendAsync(Request("resources/suggestions?view=hidden", "suggestions.read"))).StatusCode);

        var first = await List(client, "catalog");
        var second = await List(client, "catalog", "?cursor=" + Uri.EscapeDataString(first.NextCursor!));
        Assert.Empty(first.Items.Select(i => i.Id).Intersect(second.Items.Select(i => i.Id)));
        var tool = Assert.Single((await List(client, "catalog", "?q=first-tool")).Items);
        Assert.Equal("MIT", tool.Values["license"]);
        (await client.SendAsync(Edit("catalog", tool, "hide", Guid.NewGuid()))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync(root + "/items/first-tool")).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ICatalogSeedImporter>().ImportAsync();
        var hidden = Assert.Single((await List(client, "catalog", "?view=hidden")).Items);
        Assert.Empty((await List(client, "catalog", "?view=visible&q=first-tool")).Items);
        (await client.SendAsync(Edit("catalog", hidden, "restore", Guid.NewGuid()))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(Edit("catalog", tool, "hide", Guid.NewGuid()))).StatusCode);
        (await member.GetAsync(root + "/items/first-tool")).EnsureSuccessStatusCode();

        var db = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
        db.SubjectNameSuggestions.Add(SubjectNameSuggestion.Suggest(SubjectKind.Condition, "Alias", "condition-0123456789abcdef",
            "Name", "Short form.", "stub", DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();
        var match = Assert.Single((await List(client, "matches")).Items);
        (await client.SendAsync(Edit("matches", match, "approve", Guid.NewGuid()))).EnsureSuccessStatusCode();
        var approved = Assert.Single((await List(client, "matches", "?view=decided&q=approved")).Items);
        (await client.SendAsync(Edit("matches", approved, "reject", Guid.NewGuid()))).EnsureSuccessStatusCode();
        Assert.Single((await List(client, "matches", "?q=rejected")).Items);
        Assert.Equal(6, await db.CurationReceipts.CountAsync());
    }

    // Dispatch commands inside the original signed HTTP scope, after endpoint authorization.
    // A valid read grant must not authorize a nested provider change or a legacy mutator.
    private sealed class CapabilityProbe : IStartupFilter
    {
        public List<string> Checked { get; } = [];

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, run) =>
            {
                var capability = context.Request.Path.Value switch
                {
                    Root + "manifest" => "manifest",
                    Root + "resources/catalog" => "catalog.read",
                    _ => null
                };
                if (capability != null && !Checked.Contains(capability))
                    context.Response.OnStarting(async () =>
                    {
                        if (context.Response.StatusCode != 200) return;
                        const string sub = "user|ada";
                        var curators = context.RequestServices.GetRequiredService<ICatalogCurators>();
                        Assert.True(curators.IsCurator(sub, capability));
                        Assert.False(curators.IsCurator(sub));
                        var sender = context.RequestServices.GetRequiredService<ISender>();
                        foreach (var command in new object[]
                        {
                            new ApplyCuration(sub, "catalog", "hide", "samtools", "1", "test", Guid.NewGuid(), null),
                            new SetCatalogItemHidden(sub, "samtools", true),
                            new SetCatalogItemHidden(sub, "samtools", false),
                            new RejectCatalogSuggestion(sub, Guid.NewGuid()),
                            new DecideSubjectName(sub, Guid.NewGuid(), true),
                            new CurationPage(sub, "suggestions", null, null)
                        })
                        {
                            var error = await Assert.ThrowsAsync<RuleException>(() => sender.Send(command));
                            Assert.Equal("Not found.", error.Message);
                        }
                        Checked.Add(capability);
                    });
                return run(context);
            });
            next(app);
        };
    }
}
