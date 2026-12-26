using System.Net;
using Biostox.Application.Markets;
using Biostox.Infrastructure.Finnhub;
using Biostox.Infrastructure.MarketData;
using Biostox.Infrastructure.Polygon;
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

    [Fact]
    public async Task InvalidBaseUrl_FailsStartup()
    {
        await using var factory = new BiostoxApiFactory(new Dictionary<string, string?> { ["Finnhub:BaseUrl"] = "not a url" });

        var act = () => factory.CreateClient();

        act.Should().Throw<Exception>().Which.ToString().Should().Contain("Finnhub:BaseUrl");
    }

    [Theory]
    [InlineData(nameof(IFinnhubClient))]
    [InlineData(nameof(IPolygonClient))]
    public void ProviderHttpClients_BoundTimeAndResponseSize(string client)
    {
        using var services = new ServiceCollection()
            .AddLogging()
            .AddBiostoxMarketData(new ConfigurationBuilder().Build(), runsWorker: false)
            .BuildServiceProvider();

        var http = services.GetRequiredService<IHttpClientFactory>().CreateClient(client);

        http.Timeout.Should().Be(TimeSpan.FromSeconds(15));
        http.MaxResponseContentBufferSize.Should().Be(MarketDataServiceCollectionExtensions.MaxResponseBytes);
    }

    [Fact]
    public async Task FinnhubClient_WithoutKey_MakesNoRequests()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK, "{}");
        var client = new FinnhubClient(new HttpClient(handler), Options.Create(new FinnhubOptions()), Unpaced, NullLogger<FinnhubClient>.Instance);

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
            new HttpClient(handler), Options.Create(new FinnhubOptions { ApiKey = "finnhub-key" }), Unpaced, NullLogger<FinnhubClient>.Instance);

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
        var client = new PolygonClient(new HttpClient(handler), Options.Create(new PolygonOptions()), Unpaced, NullLogger<PolygonClient>.Instance);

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
            new HttpClient(handler), Options.Create(new PolygonOptions { ApiKey = "polygon-key" }), Unpaced, NullLogger<PolygonClient>.Instance);

        var candles = await client.GetCandlesAsync("MRNA", "D", From, To);

        candles!.Close.Should().Equal(1.5m);
        candles.Timestamps.Should().Equal(1_760_000_000);
        handler.Requests.Single().Headers.Authorization!.ToString().Should().Be("Bearer polygon-key");
    }
}
