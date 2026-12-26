using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Api;

/// <summary><c>GET /api/config</c>: what is Biostox's own in it. The shared packages test the rest.</summary>
public class ConfigEndpointTests
{
    [Fact]
    public async Task ByDefault_AiAndPricesAreOff()
    {
        var config = await ReadAsync([]);

        var app = config.GetProperty("app");
        app.GetProperty("name").GetString().Should().Be("Biostox");
        app.GetProperty("version").GetString().Should().NotBeNullOrWhiteSpace().And.NotContain("+");
        config.GetProperty("signIn").GetProperty("clientId").GetString().Should().Be("biostox");
        var features = config.GetProperty("customization").GetProperty("features");
        features.EnumerateObject().Select(f => (f.Name, f.Value.GetBoolean()))
            .Should().BeEquivalentTo([("apiKeys", true), ("mcp", true), ("connectors", true), ("assistant", true)]);
        var settings = config.GetProperty("settings");
        settings.EnumerateObject().Select(s => s.Name).Should().Equal("ai", "marketData");
        settings.GetProperty("ai").GetProperty("models").EnumerateArray().Should().BeEmpty("without a model there is no Ask");
        settings.GetProperty("marketData").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Models_ListTheDefaultFirst_WithNamesAndMultipliers()
    {
        var config = await ReadAsync(new()
        {
            ["Ai:Provider"] = "openai",
            ["Ai:BaseUrl"] = "http://localhost:11434/v1",
            ["Ai:Model"] = "gemini-helium",
            ["Ai:Models:0:Id"] = "gemini-4-neon",
            ["Ai:Models:0:UsageMultiplier"] = "2",
            ["Ai:Models:1:Id"] = "gemini-4-carbon",
            ["Ai:Models:1:Name"] = "Carbon",
            ["Ai:Models:1:UsageMultiplier"] = "2.5"
        });

        var models = config.GetProperty("settings").GetProperty("ai").GetProperty("models").EnumerateArray().ToList();
        models.Should().AllSatisfy(m => m.EnumerateObject().Select(p => p.Name).Should().Equal("id", "name", "usageMultiplier", "default"));
        models.Select(m => (m.GetProperty("id").GetString(), m.GetProperty("name").GetString(), m.GetProperty("usageMultiplier").GetDecimal(),
            m.GetProperty("default").GetBoolean())).Should().Equal(
            ("gemini-helium", "Gemini Helium", 1m, true),
            ("gemini-4-neon", "Gemini 4 Neon", 2m, false),
            ("gemini-4-carbon", "Carbon", 2.5m, false));
    }

    [Theory]
    [InlineData("Finnhub:ApiKey", "market-key")]
    [InlineData("Polygon:ApiKey", "market-key")]
    [InlineData("Iex:Enabled", "true")]
    public async Task EachMarketDataProvider_TurnsPricesOn(string setting, string value)
    {
        var config = await ReadAsync(new() { [setting] = value });

        config.GetProperty("settings").GetProperty("marketData").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task NoSecretIsInIt()
    {
        string[] secrets = ["ai-secret-key", "finnhub-secret", "polygon-secret", "db-password", "service-secret"];

        var config = await ReadAsync(new()
        {
            ["Ai:Provider"] = "gemini",
            ["Ai:ApiKey"] = secrets[0],
            ["Finnhub:ApiKey"] = secrets[1],
            ["Polygon:ApiKey"] = secrets[2],
            ["Database:Password"] = secrets[3],
            ["Accounts:ClientSecret"] = secrets[4]
        });

        secrets.Should().NotContain(secret => config.GetRawText().Contains(secret));
    }

    private static async Task<JsonElement> ReadAsync(Dictionary<string, string?> settings)
    {
        await using var factory = new BiostoxApiFactory(settings);
        return await factory.CreateClient().GetFromJsonAsync<JsonElement>("/api/config");
    }
}
