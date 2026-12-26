using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Biostox.Application.Assistant;
using Biostox.Application.Tools;
using Biostox.Application.Workspaces;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Biostox.Infrastructure.Intelligence;
using Biostox.Infrastructure.Workspaces;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Biostox.Tests.Tools;

/// <summary>
/// The API on a migrated, seeded PostgreSQL database, and a team: Alice owns <c>acme</c>, Bob is a
/// Member, Carol a Viewer; Eve belongs to no team. Tools are resolved in a new scope per call, as MCP and the assistant
/// do per request, and every answer is checked against its output schema and the size bound, and that Ask can cite its records.
/// </summary>
public sealed partial class ToolsHarness : IAsyncDisposable
{
    public const ToolScope All = ToolScope.Read | ToolScope.Follow;

    private readonly TemporaryDatabase _database;

    private ToolsHarness(TemporaryDatabase database, BiostoxApiFactory factory)
    {
        _database = database;
        Factory = factory;
    }

    public BiostoxApiFactory Factory { get; }
    public TemporaryDatabase Database => _database;

    public HttpClient Alice { get; private set; } = null!;
    public HttpClient Bob { get; private set; } = null!;
    public HttpClient Carol { get; private set; } = null!;
    public HttpClient Eve { get; private set; } = null!;

    public const string Team = "acme";

    /// <summary>A harness with <paramref name="settings"/> added to the defaults.</summary>
    public static async Task<ToolsHarness> CreateAsync(
        Dictionary<string, string?>? settings = null, Action<IServiceCollection>? configure = null)
    {
        var database = TemporaryDatabase.Create();
        var harness = new ToolsHarness(database, new BiostoxApiFactory(settings, configure, database));
        await harness.TeamAsync();
        return harness;
    }

    private async Task TeamAsync()
    {
        Alice = await Factory.SignInAsync("Alice", ClaimWorkspace.Team("owner"));
        Bob = await Factory.SignInAsync("Bob", ClaimWorkspace.Team("member"));
        Carol = await Factory.SignInAsync("Carol", ClaimWorkspace.Team("viewer"));
        Eve = await Factory.SignInAsync("Eve");
    }

    /// <summary>Deletes <c>acme</c> as the worker does when Accounts reports it deleted.</summary>
    public async Task DeleteTeamAsync()
    {
        var team = await WorkspaceAsync(Team);
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ITeamEraser>().EraseAsync(team.ExternalId, 2, default);
    }

    public async Task<User> UserAsync(string sub)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IWorkspaceStore>().UserAsync(sub, default))!;
    }

    public async Task<Workspace> WorkspaceAsync(string slug)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<WorkspacesDbContext>().Workspaces.SingleAsync(w => w.Slug == slug));
    }

    public async Task<string> PersonalSlugAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/workspaces")).EnumerateArray()
        .Single(w => w.GetProperty("kind").GetString() == "Personal").GetProperty("slug").GetString()!;

    /// <summary>A caller for <paramref name="sub"/> in <paramref name="slug"/> (acme), as an API key would make it.</summary>
    public async Task<ToolCaller> CallerAsync(string sub, ToolScope scopes = All, string slug = Team, ToolClient client = ToolClient.ApiKey)
    {
        var user = await UserAsync(sub);
        var workspace = await WorkspaceAsync(slug);
        return new ToolCaller(user.Sub, user.Id, workspace.Id, workspace.Slug, scopes, client, client == ToolClient.ApiKey ? Guid.NewGuid() : null);
    }

    public async Task<ToolResult> CallAsync(ToolCaller caller, string tool, object? input = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var found = scope.ServiceProvider.GetRequiredService<IToolRegistry>().Find(tool) ?? throw new InvalidOperationException($"No tool {tool}.");
        var result = await found.InvokeAsync(caller, JsonSerializer.SerializeToElement(input ?? new { }), default);
        ToolSchema.FindError(result.Structured, found.OutputSchema).Should().BeNull($"{tool}'s answer fits its output schema");
        BiostoxTool<object>.SizeOf(result.Structured, result.Text).Should().BeLessThanOrEqualTo(new ToolsOptions().MaxResultBytes);
        result.Text.Should().StartWith(ToolText.Notice, $"{tool}'s text says its source text is untrusted");
        if (found.Clients.Contains(ToolClient.Assistant))
            await AskCanCiteAsync(scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>(), tool, result);
        return result;
    }

    /// <summary>Ask can cite every record that the model reads in the text, by the title the tool gave for it.</summary>
    private static async Task AskCanCiteAsync(IntelligenceDbContext db, string tool, ToolResult result)
    {
        var named = IdsInText().Matches(result.Text).Select(m => m.Groups[1].Value).Distinct().ToList();
        var records = await db.Developments.Where(d => named.Contains(d.Id)).Select(d => d.Id).ToListAsync();
        if (records.Count == 0)
            return;
        var material = new AssistantMaterial();
        material.Add(tool, result.Structured, result.Text);
        material.Ids.Should().Contain(records, $"an answer from {tool} can cite what it lists");
        records.Should().OnlyContain(id => material.TitleOf(id)!.Length > 0, $"{tool} names what it lists");
    }

    [GeneratedRegex("id `([^`]+)`")]
    private static partial Regex IdsInText();

    /// <summary>Calls the tool and expects a refusal with <paramref name="code"/>.</summary>
    public async Task<ToolException> RefusedAsync(ToolCaller caller, string tool, object? input, string code)
    {
        var act = () => CallAsync(caller, tool, input);
        var refusal = (await act.Should().ThrowAsync<ToolException>()).Which;
        refusal.Code.Should().Be(code, $"{tool}: {refusal.Message}");
        return refusal;
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await _database.DisposeAsync();
    }
}
