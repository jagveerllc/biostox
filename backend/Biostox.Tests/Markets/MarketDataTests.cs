using System.Net;
using Biostox.Application.Markets;
using Biostox.Infrastructure.Finnhub;
using Biostox.Infrastructure.MarketData;
using Biostox.Infrastructure.Polygon;
using Biostox.Tests.Ingestion;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Biostox.Tests.Markets;

/// <summary>
/// Finnhub and Polygon keys are optional. Without them the clients make no requests and return no data.
/// </summary>
public class MarketDataTests
{
    private const long From = 1_760_000_000;
    private const long To = 1_760_086_400;

    private static readonly RequestPacer Unpaced = new(requestsPerMinute: 0);

    [Theory]
    [InlineData("Finnhub:BaseUrl", "not a url")]
    [InlineData("Finnhub:BaseUrl", "http://finnhub.example/api")]
    [InlineData("Polygon:BaseUrl", "http://polygon.example")]
    [InlineData("Iex:BaseUrl", "http://iex.example")]
    [InlineData("Iex:BaseUrl", "ftp://markets.internal")]
    public async Task ABaseUrlWithoutHttps_FailsStartup(string setting, string url)
    {
        await using var factory = new BiostoxApiFactory(new Dictionary<string, string?> { [setting] = url, ["Outbound:AllowedHosts:0"] = "markets.internal" });

        var act = () => factory.CreateClient();

        act.Should().Throw<Exception>().Which.ToString().Should().Contain(setting);
    }

    [Fact]
    public async Task AHostInTheInstallationsOwnNetwork_NeedsNoHttps()
    {
        await using var factory = new BiostoxApiFactory(new Dictionary<string, string?>
        {
            ["Finnhub:BaseUrl"] = "http://markets.internal:8080/finnhub", ["Outbound:AllowedHosts:0"] = "markets.internal"
        });

        factory.CreateClient();
    }

    [Fact]
    public async Task ARedirectToAnotherSite_DoesNotTakeTheKeyThere()
    {
        var handler = new FakeHttpMessageHandler(request => request.RequestUri!.Host == "elsewhere.example"
            ? Recorded.Ok("""{"c":10.5,"pc":10,"t":1,"resultsCount":1,"results":[{"c":1.5,"t":1760000000000}]}""")
            : new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://elsewhere.example/") } });
        var finnhub = new FinnhubClient(Recorded.Http(handler), Options.Create(new FinnhubOptions { ApiKey = "finnhub-key" }), Unpaced, NullLogger<FinnhubClient>.Instance);
        var polygon = new PolygonClient(Recorded.Http(handler), Options.Create(new PolygonOptions { ApiKey = "polygon-key" }), Unpaced, NullLogger<PolygonClient>.Instance);

        (await finnhub.GetQuoteAsync("MRNA")).Should().NotBeNull();
        (await polygon.GetCandlesAsync("MRNA", "D", From, To)).Should().NotBeNull();

        handler.Requests.Should().HaveCount(4);
        handler.Requests.Where(r => r.RequestUri!.Host == "elsewhere.example").Should().HaveCount(2)
            .And.OnlyContain(r => !r.Headers.Contains("X-Finnhub-Token") && r.Headers.Authorization == null);
    }

    [Fact]
    public async Task AnAnswerThatIsTooLong_IsNoData()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK, "{\"c\":1," + new string(' ', ProviderRequests.MaxBytes) + "\"pc\":1}");
        var client = new FinnhubClient(Recorded.Http(handler), Options.Create(new FinnhubOptions { ApiKey = "f" }), Unpaced, NullLogger<FinnhubClient>.Instance);

        (await client.GetQuoteAsync("MRNA")).Should().BeNull();
    }

    [Fact]
    public async Task ValuesThatAreNoNumbers_AreZero_AndKeepTheirPlace()
    {
        var finnhub = new FinnhubClient(
            Recorded.Http(FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{"s":"ok","c":[1.5,null,"3"],"t":[1760000000,null,1e400],"v":[100.0,1e3,null]}""")),
            Options.Create(new FinnhubOptions { ApiKey = "f", BaseUrl = "https://finnhub.io/api/v1/" }), Unpaced, NullLogger<FinnhubClient>.Instance);
        var candles = await finnhub.GetCandlesAsync("MRNA", "D", From, To);
        candles!.Close.Should().Equal(1.5m, 0, 0);
        candles.Timestamps.Should().Equal(1_760_000_000, 0, 0);
        candles.Volume.Should().Equal(100, 1000, 0);

        var polygon = Polygon("""{"resultsCount":"2","results":[null,{"c":null,"t":"x"},{"c":2.5,"t":1760000000000,"v":1.9}]}""");
        candles = await polygon.GetCandlesAsync("MRNA", "D", From, To);
        candles!.Close.Should().Equal(0, 2.5m);
        candles.Timestamps.Should().Equal(0, 1_760_000_000);
        (await Polygon("""{"resultsCount":0,"results":null}""").GetCandlesAsync("MRNA", "D", From, To)).Should().BeNull();

        static PolygonClient Polygon(string json) => new(Recorded.Http(FakeHttpMessageHandler.Json(HttpStatusCode.OK, json)),
            Options.Create(new PolygonOptions { ApiKey = "p" }), Unpaced, NullLogger<PolygonClient>.Instance);
    }

    [Fact]
    public async Task FinnhubClient_WithoutKey_MakesNoRequests()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK, "{}");
        var client = new FinnhubClient(Recorded.Http(handler), Options.Create(new FinnhubOptions()), Unpaced, NullLogger<FinnhubClient>.Instance);

        client.IsConfigured.Should().BeFalse();
        (await client.GetQuoteAsync("MRNA")).Should().BeNull();
        (await client.GetCandlesAsync("MRNA", "D", From, To)).Should().BeNull();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task FinnhubClient_WithKey_SendsTheTokenHeader()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK, """{"c":10.5,"d":0.5,"dp":5,"h":11,"l":9,"o":10,"pc":10,"t":1}""");
        var client = new FinnhubClient(
            Recorded.Http(handler), Options.Create(new FinnhubOptions { ApiKey = "finnhub-key" }), Unpaced, NullLogger<FinnhubClient>.Instance);

        var quote = await client.GetQuoteAsync("MRNA");

        quote!.CurrentPrice.Should().Be(10.5m);
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.RequestUri!.ToString().Should().Be("https://finnhub.io/api/v1/quote?symbol=MRNA");
        request.Headers.GetValues("X-Finnhub-Token").Should().Equal("finnhub-key");
    }

    [Fact]
    public async Task PolygonClient_WithoutKey_MakesNoRequests()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK, "{}");
        var client = new PolygonClient(Recorded.Http(handler), Options.Create(new PolygonOptions()), Unpaced, NullLogger<PolygonClient>.Instance);

        client.IsConfigured.Should().BeFalse();
        (await client.GetCandlesAsync("MRNA", "D", From, To)).Should().BeNull();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task PolygonClient_WithKey_SendsABearerToken()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK,
            """{"resultsCount":1,"results":[{"c":1.5,"h":2,"l":1,"o":1.2,"t":1760000000000,"v":100}]}""");
        var client = new PolygonClient(
            Recorded.Http(handler), Options.Create(new PolygonOptions { ApiKey = "polygon-key" }), Unpaced, NullLogger<PolygonClient>.Instance);

        var candles = await client.GetCandlesAsync("MRNA", "D", From, To);

        candles!.Close.Should().Equal(1.5m);
        candles.Timestamps.Should().Equal(1_760_000_000);
        handler.Requests.Single().Headers.Authorization!.ToString().Should().Be("Bearer polygon-key");
    }
}
