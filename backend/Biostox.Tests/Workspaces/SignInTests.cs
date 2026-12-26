using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Workspaces;

/// <summary>
/// What Biostox keeps of the workspaces in an access token (docs/workspaces.md), on PostgreSQL: people, workspaces,
/// roles and plans follow the newest thing Accounts said.
/// </summary>
public sealed class SignInTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly ClaimWorkspace Acme = ClaimWorkspace.Team();

    [PostgresFact]
    public async Task WorkspacesFollowTheNewestToken()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);

        (await ListAsync(factory, 1)).Should().Equal("ada Personal Owner free");
        (await ListAsync(factory, 2, Acme)).Should().Equal("ada Personal Owner free", "acme Team Member team");
        (await ListAsync(factory, 3, Acme with { Role = "admin", Slug = "acme-labs", Tier = "pro", Revision = 2 }))
            .Should().Equal("ada Personal Owner free", "acme-labs Team Admin pro");
        (await ListAsync(factory, 1)).Should().Equal(["ada Personal Owner free", "acme-labs Team Admin pro"], "an older token changes nothing");
        (await ListAsync(factory, 4)).Should().Equal("ada Personal Owner free");
        (await ListAsync(factory, 5, Acme with { Revision = 3 })).Should().Equal("ada Personal Owner free", "acme Team Member team");
        (await database.ScalarAsync("""SELECT count(*) FROM "Workspaces" """)).Should().Be(2, "it was the same team all along");
    }

    [PostgresFact]
    public async Task AMembersOlderToken_DoesntRollTheTeamBack()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        await factory.SignInAsync("Ada", Acme with { Name = "Acme Labs", Slug = "acme-labs", Tier = "pro", Revision = 5 });

        var bob = await factory.SignInAsync("Bob", Acme with { Role = "viewer", Revision = 4 });

        (await ReadAsync(bob)).Should().Equal("bob Personal Owner free", "acme-labs Team Viewer pro");
    }

    [PostgresFact]
    public async Task ManyFirstRequestsAtOnce_AddThePersonAndTheirWorkspacesOnce()
    {
        await using var database = TemporaryDatabase.Create();
        await using var first = new BiostoxApiFactory(database: database);
        first.CreateClient();
        await using var second = new BiostoxApiFactory(database: database);

        var answers = await Task.WhenAll(Enumerable.Range(0, 24).Select(i =>
            (i % 2 == 0 ? first : second).SignedIn(i % 3 == 0 ? "Bob" : "Ada", Acme).GetAsync("/api/workspaces")));

        answers.Should().OnlyContain(a => a.StatusCode == HttpStatusCode.OK);
        (await database.ScalarAsync("""SELECT count(*) FROM "Users" """)).Should().Be(2);
        (await database.ScalarAsync("""SELECT count(*) FROM "Workspaces" """)).Should().Be(3);
        (await database.ScalarAsync("""SELECT count(*) FROM "WorkspaceMembers" """)).Should().Be(4);
    }

    [PostgresFact]
    public async Task ATokenWithoutReadableWorkspaces_ChangesNothing()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        await factory.SignInAsync("Ada", Acme);

        (await ReadAsync(factory.With(factory.Accounts.Token("Ada", """[{"id":"ws_acme"}]""", Now.AddMinutes(1)))))
            .Should().Equal("ada Personal Owner free", "acme Team Member team");
        var newcomer = await factory.With(factory.Accounts.Token("Eve", workspaces: null)).GetAsync("/api/workspaces");
        newcomer.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await newcomer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString().Should().Be("account-not-ready");
    }

    /// <summary>Ada signs in with a token of that minute, and what the web app then lists.</summary>
    private static Task<IEnumerable<string>> ListAsync(BiostoxApiFactory factory, int minute, params ClaimWorkspace[] teams) =>
        ReadAsync(factory.With(factory.Accounts.Token("Ada", ClaimWorkspace.Claim([ClaimWorkspace.Personal("Ada"), .. teams]),
            Now.AddMinutes(minute - 10))));

    private static async Task<IEnumerable<string>> ReadAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/workspaces")).EnumerateArray().Select(w =>
            $"{w.GetProperty("slug")} {w.GetProperty("kind")} {w.GetProperty("role")} {w.GetProperty("entitlements").GetProperty("tier")}").ToList();
}
