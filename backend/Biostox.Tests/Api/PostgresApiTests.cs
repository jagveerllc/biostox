using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Infrastructure.MarketData;
using Biostox.Infrastructure.Workspaces;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Biostox.Tests.Api;

/// <summary>
/// The API on a real, freshly migrated database. Needs <c>BIOSTOX_TEST_POSTGRES</c>.
/// </summary>
public class PostgresApiTests
{
    [PostgresFact]
    public async Task DefaultSetup_ExploreAndCatalogsWork_WithoutIntelligenceAiOrMarketDataSettings()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var client = factory.SignedIn();

        (await client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("catalogCurator").GetBoolean().Should().BeFalse();

        var workspaces = await client.GetFromJsonAsync<JsonElement>("/api/workspaces");
        var personal = workspaces.EnumerateArray().Should().ContainSingle().Subject;
        personal.GetProperty("kind").GetString().Should().Be("Personal");
        personal.GetProperty("role").GetString().Should().Be("Owner");
        personal.GetProperty("entitlements").GetProperty("tier").GetString().Should().Be("free");
        personal.GetProperty("entitlements").GetProperty("features").EnumerateArray().Select(f => f.GetString()).Should().BeEquivalentTo("agents", "ai");
        var w = $"/api/workspaces/{personal.GetProperty("slug").GetString()}";

        // Explore answers from the bundled collection, imported at startup, with no Intelligence setting at all.
        var explore = await ReadAsync(await client.PostAsJsonAsync($"{w}/explore/query", new { since = "all" }));
        explore.GetProperty("total").GetInt32().Should().Be(437);
        explore.GetProperty("items").GetArrayLength().Should().Be(50);
        var brain = await ReadAsync(await client.PostAsJsonAsync($"{w}/explore/query", new { structure = "brain", since = "all" }));
        brain.GetProperty("items").GetArrayLength().Should().BeGreaterThan(0);

        var catalogs = await ReadAsync(await client.GetAsync($"{w}/catalogs"));
        catalogs.GetProperty("catalogs").GetArrayLength().Should().BeGreaterThan(0);
        catalogs.GetProperty("items").GetArrayLength().Should().BeGreaterThan(0);

        (await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/query", new { }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// The worker role starts, migrates nothing, and answers its health probes; with ingestion off it only
    /// sends charges and follows deletions in Accounts (with it on, it hosts the scheduler too: IngestionTests).
    /// </summary>
    [PostgresFact]
    public async Task WorkerRole_PassesItsHealthChecks_AndServesNoApi()
    {
        await using var database = TemporaryDatabase.Create();
        await using (var api = Factory(database))
            api.CreateClient();

        await using var worker = Factory(database, new() { ["App:Role"] = "worker", ["Database:Migrate"] = "skip", ["Ingestion:Enabled"] = "false" });
        var client = worker.CreateClient();

        (await client.GetAsync("/health/live")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/health/ready")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/api/config")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        worker.Services.GetServices<IHostedService>().Select(service => service.GetType())
            .Where(type => type.FullName!.StartsWith("Biostox.", StringComparison.Ordinal))
            .Should().Equal([typeof(MarketDataWorker), typeof(FilePricesWorker), typeof(BriefingWorker)], "the shared package's worker follows Accounts");
    }

    private static BiostoxApiFactory Factory(TemporaryDatabase database, Dictionary<string, string?>? settings = null) =>
        new(settings, database: database);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }
}
