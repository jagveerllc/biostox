using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Biostox.Application.Markets;
using Biostox.Infrastructure.Finnhub;
using Biostox.Infrastructure.MarketData;
using Biostox.Infrastructure.Polygon;
using Biostox.Tests.Ingestion;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Jagveer.Platform.Runtime.Outbound;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Biostox.Tests.Markets;

/// <summary>
/// The free plans allow Polygon 5 and Finnhub 60 requests a minute. The clients pace their requests to
/// <c>RequestsPerMinute</c>, and a timed-out request returns no data instead of failing the caller.
/// </summary>
public class MarketDataPacingTests
{
    [Fact]
    public void Pacer_SpacesRequestsEvenly()
    {
        var clock = new ManualClock();
        var pacer = new RequestPacer(requestsPerMinute: 5, clock);

        pacer.Interval.Should().Be(TimeSpan.FromSeconds(12));
        pacer.Reserve().Should().Be(TimeSpan.Zero);
        pacer.Reserve().Should().Be(TimeSpan.FromSeconds(12));
        pacer.Reserve().Should().Be(TimeSpan.FromSeconds(24));

        clock.Advance(TimeSpan.FromSeconds(60));
        pacer.Reserve().Should().Be(TimeSpan.Zero, "slots that went unused are not saved up");
        pacer.Reserve().Should().Be(TimeSpan.FromSeconds(12));
    }

    [Fact]
    public void Pacer_WithZero_DoesNotPace()
    {
        var pacer = new RequestPacer(requestsPerMinute: 0, new ManualClock());

        Enumerable.Range(0, 1000).Select(_ => pacer.Reserve()).Should().AllBeEquivalentTo(TimeSpan.Zero);
    }

    [Theory]
    [InlineData(null, false, 30)]
    [InlineData(5, false, 5)]
    [InlineData(600, false, 30)]
    [InlineData(5, true, 5)]
    [InlineData(-5, true, 0)]
    public async Task ARefusedRequest_IsSentAgain_WhenTheProviderSays(int? retryAfter, bool asDate, int expected)
    {
        foreach (var requestsPerMinute in new[] { 0, 6000 })
        {
            var clock = new SkippingClock();
            var pacer = new RequestPacer(requestsPerMinute, clock);
            var answers = new Queue<HttpStatusCode>([HttpStatusCode.TooManyRequests, HttpStatusCode.OK]);
            var asked = new List<DateTimeOffset>();

            var response = await pacer.SendAsync(() =>
            {
                asked.Add(clock.GetUtcNow());
                var answer = new HttpResponseMessage(answers.Dequeue());
                answer.Headers.Date = clock.GetUtcNow();
                if (retryAfter is { } seconds)
                    answer.Headers.RetryAfter = asDate ? new(clock.GetUtcNow().AddSeconds(seconds)) : new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
                return Task.FromResult(new OutboundResponse(answer.StatusCode, new Uri("https://provider.example/"), [], answer.Headers, answer.Content.Headers));
            }, CancellationToken.None);

            response.Status.Should().Be(HttpStatusCode.OK);
            (asked[1] - asked[0]).Should().BeCloseTo(TimeSpan.FromSeconds(expected), pacer.Interval);
        }
    }

    [Fact]
    public async Task AProviderThatKeepsRefusing_IsAskedThreeTimes_AndAnotherFailureOnce()
    {
        var refusing = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        (await Finnhub(refusing).GetQuoteAsync("MRNA")).Should().BeNull();
        refusing.Requests.Should().HaveCount(RequestPacer.MaxAttempts);

        refusing = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        (await new PolygonClient(Recorded.Http(refusing), Options.Create(new PolygonOptions { ApiKey = "p" }),
            new RequestPacer(0, new SkippingClock()), NullLogger<PolygonClient>.Instance).GetCandlesAsync("MRNA", "D", 1, 2)).Should().BeNull();
        refusing.Requests.Should().HaveCount(RequestPacer.MaxAttempts);

        var broken = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        (await Finnhub(broken).GetQuoteAsync("MRNA")).Should().BeNull();
        broken.Requests.Should().ContainSingle();

        RequestPacer.LevelOf(new HttpRequestException(null, null, HttpStatusCode.TooManyRequests)).Should().Be(LogLevel.Debug);
        RequestPacer.LevelOf(new HttpRequestException(null, null, HttpStatusCode.BadGateway)).Should().Be(LogLevel.Warning);

        static FinnhubClient Finnhub(HttpMessageHandler handler) => new(Recorded.Http(handler),
            Options.Create(new FinnhubOptions { ApiKey = "f" }), new RequestPacer(0, new SkippingClock()), NullLogger<FinnhubClient>.Instance);
    }

    [Theory]
    [InlineData("2026-11-25T14:00Z", "2026-11-25T14:20Z", true)] // Wednesday, open
    [InlineData("2026-11-25T21:20Z", "2026-11-26T02:00Z", true)] // the close may not have been in yet
    [InlineData("2026-11-25T21:30Z", "2026-11-26T13:00Z", false)] // the night after it
    [InlineData("2026-11-25T21:30Z", "2026-11-26T13:31Z", true)] // the next morning
    [InlineData("2026-11-27T21:45Z", "2026-11-30T13:00Z", false)] // a weekend
    [InlineData("2026-11-27T21:45Z", "2026-11-30T13:30Z", true)]
    [InlineData("2026-11-20T21:45Z", "2026-11-28T12:00Z", true)] // a week without a price
    public void Prices_ChangeOnlyWhileTheMarketIsOpen(string since, string now, bool traded) =>
        UsMarketHours.TradedSince(DateTimeOffset.Parse(since, CultureInfo.InvariantCulture), DateTimeOffset.Parse(now, CultureInfo.InvariantCulture)).Should().Be(traded);

    [Fact]
    public async Task Pacer_WaitsForItsSlot()
    {
        var pacer = new RequestPacer(requestsPerMinute: 600); // one every 100 ms
        var stopwatch = Stopwatch.StartNew();

        for (var i = 0; i < 4; i++)
            await pacer.WaitAsync(CancellationToken.None);

        stopwatch.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(290));
    }

    [Fact]
    public void Pacers_DefaultToTheFreePlans_AndFollowConfiguration()
    {
        using var defaults = Services(new Dictionary<string, string?>());
        defaults.GetRequiredService<MarketDataPacers>().Finnhub.Interval.Should().Be(TimeSpan.FromSeconds(1));
        defaults.GetRequiredService<MarketDataPacers>().Polygon.Interval.Should().Be(TimeSpan.FromSeconds(12));

        using var configured = Services(new Dictionary<string, string?>
        {
            ["Finnhub:RequestsPerMinute"] = "300",
            ["Polygon:RequestsPerMinute"] = "0"
        });
        configured.GetRequiredService<MarketDataPacers>().Finnhub.Interval.Should().Be(TimeSpan.FromMilliseconds(200));
        configured.GetRequiredService<MarketDataPacers>().Polygon.Interval.Should().Be(TimeSpan.Zero);
    }

    [Theory]
    [InlineData("Finnhub:RequestsPerMinute")]
    [InlineData("Polygon:RequestsPerMinute")]
    public void NegativeRequestsPerMinute_FailsStartup(string key)
    {
        using var factory = new BiostoxApiFactory(new Dictionary<string, string?> { [key] = "-1" });

        var act = () => factory.CreateClient();

        act.Should().Throw<Exception>().Which.ToString().Should().Contain(key);
    }

    [Fact]
    public async Task Clients_ShareTheProcessWidePacer()
    {
        var handler = FakeHttpMessageHandler.Json(HttpStatusCode.OK, "{}");
        using var services = Services(new Dictionary<string, string?> { ["Finnhub:ApiKey"] = "f" },
            s => s.AddHttpClient(OutboundHttp.ClientName).ConfigurePrimaryHttpMessageHandler(() => handler));

        services.GetRequiredService<IFinnhubClient>().Should().NotBeSameAs(services.GetRequiredService<IFinnhubClient>());
        var pacer = services.GetRequiredService<MarketDataPacers>().Finnhub;
        await services.GetRequiredService<IFinnhubClient>().GetQuoteAsync("MRNA");

        pacer.Reserve().Should().BeGreaterThan(TimeSpan.FromMilliseconds(500), "the quote took the current slot");
        handler.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task FinnhubClient_TimeoutIsLoggedAndReturnsNoData()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new TaskCanceledException(
            "The request was canceled due to the configured HttpClient.Timeout of 15 seconds elapsing.",
            new TimeoutException()));
        var client = new FinnhubClient(Recorded.Http(handler), Options.Create(new FinnhubOptions { ApiKey = "f" }),
            new RequestPacer(0), NullLogger<FinnhubClient>.Instance);

        (await client.GetQuoteAsync("MRNA")).Should().BeNull();
        (await client.GetCandlesAsync("MRNA", "D", 1, 2)).Should().BeNull();
    }

    [Fact]
    public async Task PolygonClient_TimeoutIsLoggedAndReturnsNoData()
    {
        var handler = new FakeHttpMessageHandler(_ => throw new TaskCanceledException("timed out", new TimeoutException()));
        var client = new PolygonClient(Recorded.Http(handler), Options.Create(new PolygonOptions { ApiKey = "p" }),
            new RequestPacer(0), NullLogger<PolygonClient>.Instance);

        (await client.GetCandlesAsync("MRNA", "D", 1, 2)).Should().BeNull();
    }

    [Fact]
    public async Task FinnhubClient_CallerCancellationStillPropagates()
    {
        using var stopping = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        var client = new FinnhubClient(Recorded.Http(new HangingHandler()),
            Options.Create(new FinnhubOptions { ApiKey = "f" }), new RequestPacer(0), NullLogger<FinnhubClient>.Instance);

        var act = () => client.GetQuoteAsync("MRNA", stopping.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static ServiceProvider Services(Dictionary<string, string?> settings, Action<IServiceCollection>? configure = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection()
            .AddLogging()
            .AddOutbound(configuration)
            .AddBiostoxMarketData(configuration, runsWorker: false);
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new UnreachableException();
        }
    }

    /// <summary>A clock on which every wait is over at once, and has taken as long as it should.</summary>
    private sealed class SkippingClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _now += dueTime;
            return base.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now += by;
    }
}
