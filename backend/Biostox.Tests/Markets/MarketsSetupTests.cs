using Biostox.Application.Markets;
using Biostox.Infrastructure.MarketData;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Biostox.Tests.Markets;

/// <summary><c>Markets:Issuers</c> validation and where the market-data worker runs.</summary>
public sealed class MarketsSetupTests
{
    private static MarketIssuerOptions Valid() => new()
    {
        Symbol = "VRTX",
        Exchange = "Nasdaq",
        Name = "Vertex Pharmaceuticals Incorporated",
        IdentitySourceUrl = "https://www.sec.gov/files/company_tickers_exchange.json",
        Aliases = ["Vertex Pharmaceuticals Incorporated"]
    };

    [Fact]
    public void ValidIssuers_AndNone_Pass()
    {
        var validator = new MarketsOptionsValidator();

        validator.Validate(null, new MarketsOptions()).Succeeded.Should().BeTrue();
        validator.Validate(null, new MarketsOptions { Issuers = [Valid(), new() { Symbol = "9995.HK", Exchange = "HKEX", Name = "RemeGen",
            IdentitySourceUrl = "https://www.hkexnews.hk/", Aliases = ["RemeGen Co., Ltd."] }] }).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData("Symbol", "vrtx", "Markets:Issuers:0:Symbol")]
    [InlineData("Symbol", "", "Markets:Issuers:0:Symbol")]
    [InlineData("Symbol", "TOOLONGSYMBOL1", "Markets:Issuers:0:Symbol")]
    [InlineData("Exchange", " ", "Markets:Issuers:0:Exchange")]
    [InlineData("Name", "", "Markets:Issuers:0:Name")]
    [InlineData("IdentitySourceUrl", "sec.gov/files", "Markets:Issuers:0:IdentitySourceUrl")]
    [InlineData("IdentitySourceUrl", "ftp://example.org/x", "Markets:Issuers:0:IdentitySourceUrl")]
    public void InvalidFields_AreNamed(string field, string value, string message)
    {
        var issuer = Valid();
        typeof(MarketIssuerOptions).GetProperty(field)!.SetValue(issuer, value);

        var result = new MarketsOptionsValidator().Validate(null, new MarketsOptions { Issuers = [issuer] });

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain(message);
    }

    [Fact]
    public void AliasesAreRequired_AndSymbolsUnique()
    {
        var noAliases = Valid();
        noAliases.Aliases = [];
        var blankAlias = Valid();
        blankAlias.Aliases = ["Vertex", " "];

        var result = new MarketsOptionsValidator().Validate(null, new MarketsOptions { Issuers = [noAliases, blankAlias, Valid()] });

        result.FailureMessage.Should().Contain("Markets:Issuers:0:Aliases").And.Contain("Markets:Issuers:1:Aliases")
            .And.Contain("Markets:Issuers:1:Symbol VRTX is listed twice").And.Contain("Markets:Issuers:2:Symbol VRTX is listed twice");
    }

    [Fact]
    public async Task InvalidIssuers_FailStartup()
    {
        await using var factory = new BiostoxApiFactory(new Dictionary<string, string?>
        {
            ["Markets:Issuers:0:Symbol"] = "vrtx",
            ["Markets:Issuers:0:Exchange"] = "Nasdaq",
            ["Markets:Issuers:0:Name"] = "Vertex",
            ["Markets:Issuers:0:IdentitySourceUrl"] = "https://www.sec.gov/",
            ["Markets:Issuers:0:Aliases:0"] = "Vertex"
        });

        var act = () => factory.CreateClient();

        act.Should().Throw<Exception>().Which.ToString().Should().Contain("Markets:Issuers:0:Symbol");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheWorker_IsInWorkerRolesOnly(bool runsWorker)
    {
        // Without a provider it still deletes the prices of one that was in use before.
        var services = new ServiceCollection().AddBiostoxMarketData(new ConfigurationBuilder().Build(), runsWorker);

        services.Where(d => d.ServiceType == typeof(IHostedService)).Select(d => d.ImplementationType)
            .Should().Equal(runsWorker ? [typeof(MarketDataWorker)] : []);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("Finnhub:ApiKey", true)]
    [InlineData("Polygon:ApiKey", false)]
    public void IexsFiles_AreRead_UnlessPolygonHasAKey(string? key, bool read)
    {
        var settings = new Dictionary<string, string?> { ["Iex:Enabled"] = "true" };
        if (key is not null)
            settings[key] = "not-a-real-key";
        using var provider = new ServiceCollection()
            .AddBiostoxMarketData(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), runsWorker: true).BuildServiceProvider();

        provider.GetRequiredService<MarketDataSettings>().FromFiles.Should().Be(read);
    }
}
