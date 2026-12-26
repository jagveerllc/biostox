using Biostox.Application.Markets;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Markets;
using Biostox.Infrastructure.Intelligence;
using Biostox.Infrastructure.MarketData;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Biostox.Tests.Markets;

/// <summary>
/// The market-data worker's passes on PostgreSQL with scripted providers (no network, no keys): what is cached, from
/// which provider, what counts as fresh, and that a provider failure keeps the last good values.
/// </summary>
public sealed class MarketDataSyncTests
{
    private static readonly DateTimeOffset QuoteTime = new(2026, 11, 25, 11, 55, 0, TimeSpan.Zero);

    [PostgresFact]
    public async Task Quotes_AreCachedFromFinnhub_FreshOnesAreSkipped_AndAFailureKeepsTheLastGoodValue()
    {
        await using var world = await ExploreWorld.CreateAsync();
        world.Clock.Advance(TimeSpan.FromHours(2)); // 14:00 UTC on a Wednesday: the US market is open
        var finnhub = new FakeFinnhub();
        finnhub.Quotes["ABBV"] = new FinnhubQuote(228.5m, 1.25m, 0.55m, 229m, 226m, 227m, 227.25m, QuoteTime.ToUnixTimeSeconds());
        var polygon = new FakePolygon();

        var n = await InUseAsync(world);
        var first = await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default));

        first.Should().Be(new MarketSyncPass(1, n - 1, 0), "every issuer linked to a bundled record is asked for once");
        finnhub.Calls.Should().HaveCount(n).And.OnlyContain(c => c.StartsWith("quote "));
        polygon.Calls.Should().BeEmpty();
        var stored = await QuoteAsync(world, "ABBV");
        stored.Should().BeEquivalentTo(new
        {
            Price = 228.5m, Change = 1.25m, ChangePercent = 0.55m, Currency = "USD", AsOf = QuoteTime,
            Provider = MarketProviders.Finnhub, RefreshedAt = world.Clock.GetUtcNow()
        });

        // A restarted worker finds ABBV fresh and asks only for the others.
        finnhub.Calls.Clear();
        world.Clock.Advance(TimeSpan.FromMinutes(5));
        (await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default))).Should().Be(new MarketSyncPass(0, n - 1, 1));
        finnhub.Calls.Should().NotContain("quote ABBV");

        // Fifteen minutes on, the provider fails: the last good quote stays, with its time.
        world.Clock.Advance(MarketDataSync.QuoteInterval);
        finnhub.Quotes["ABBV"] = null;
        finnhub.Calls.Clear();
        (await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default))).Should().Be(new MarketSyncPass(0, n, 0));
        finnhub.Calls.Should().Contain("quote ABBV");
        (await QuoteAsync(world, "ABBV")).Should().BeEquivalentTo(new { Price = 228.5m, AsOf = QuoteTime });

        // The next good quote replaces it.
        finnhub.Quotes["ABBV"] = new FinnhubQuote(230m, 2.75m, 1.21m, 231m, 228m, 228m, 227.25m, QuoteTime.AddMinutes(20).ToUnixTimeSeconds());
        await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default));
        (await QuoteAsync(world, "ABBV")).Should().BeEquivalentTo(new { Price = 230m, AsOf = QuoteTime.AddMinutes(20) });

        // The first quote after the close is good until the market opens again.
        world.Clock.Advance(TimeSpan.FromHours(8));
        (await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default))).Refreshed.Should().Be(1);
        world.Clock.Advance(TimeSpan.FromHours(14));
        (await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default))).Fresh.Should().Be(1);
        world.Clock.Advance(TimeSpan.FromHours(2));
        (await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default))).Refreshed.Should().Be(1);
    }

    [PostgresFact]
    public async Task ATimeThatNoPriceCanHave_CostsNoOtherCompanyItsPrices()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var (finnhub, polygon) = (new FakeFinnhub(), new FakePolygon());
        await using (var db = world.Context())
            foreach (var symbol in await db.Issuers.Select(i => i.Symbol).ToListAsync())
                finnhub.Quotes[symbol] = new FinnhubQuote(10m, 1m, 1m, 11m, 9m, 10m, 9m, symbol == "ABBV" ? QuoteTime.ToUnixTimeSeconds() : long.MaxValue);
        var today = world.Today;
        var good = Candles.Daily((today.AddDays(-2), 160m), (today.AddDays(-1), 161m), (today.AddDays(-1), 162m));
        polygon.Candles["ABBV"] = good with { Timestamps = [long.MinValue, good.Timestamps[1], long.MaxValue] };

        var n = await InUseAsync(world);
        (await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default))).Should().Be(new MarketSyncPass(n, 0, 0));
        (await PassAsync(world, finnhub, polygon, s => s.RefreshHistoryAsync(skipFresh: false, default))).Should().Be(new MarketSyncPass(1, n - 1, 0));

        (await QuoteAsync(world, "ABBV")).AsOf.Should().Be(QuoteTime);
        await using var stored = world.Context();
        (await stored.MarketQuotes.Where(q => q.Symbol != "ABBV").Select(q => q.AsOf).Distinct().ToListAsync()).Should().Equal(world.Clock.GetUtcNow());
        (await BarsAsync(world, "ABBV")).Should().ContainSingle().Which.Should().BeEquivalentTo(new { Date = today.AddDays(-1), Close = 161m });
    }

    [PostgresFact]
    public async Task Quotes_NeedFinnhub_AndListingsOutsideTheUsHaveNoCurrency()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var finnhub = new FakeFinnhub { IsConfigured = false };
        var polygon = new FakePolygon();

        (await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default))).Should().Be(new MarketSyncPass(0, 0, 0));
        finnhub.Calls.Should().BeEmpty();
        polygon.Calls.Should().BeEmpty();

        MarketCurrency.Of("Nasdaq").Should().Be("USD");
        MarketCurrency.Of(" NYSE ").Should().Be("USD");
        MarketCurrency.Of("HKEX").Should().BeNull();
    }

    [PostgresFact]
    public async Task DailyCloses_ComeFromPolygon_CoverSixMonths_AndAreReplacedWhole()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var finnhub = new FakeFinnhub();
        var polygon = new FakePolygon();
        var today = world.Today;
        var from = today.AddMonths(-MarketDataSync.HistoryMonths).AddDays(-7);
        polygon.Candles["ABBV"] = Candles.Daily(
            [(from.AddDays(-10), 150m), (from.AddDays(1), 0m), .. Candles.Weekdays(from, today.AddDays(-1), 160m)]);

        var n = await InUseAsync(world);
        var first = await PassAsync(world, finnhub, polygon, s => s.RefreshHistoryAsync(skipFresh: true, default));

        first.Should().Be(new MarketSyncPass(1, n - 1, 0));
        finnhub.Calls.Should().BeEmpty("Polygon serves the closes when it is configured");
        var fromSeconds = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();
        polygon.Calls.Should().Contain($"candles ABBV D {fromSeconds} {world.Clock.GetUtcNow().ToUnixTimeSeconds()}");
        var bars = await BarsAsync(world, "ABBV");
        bars.Should().HaveCount(Candles.Weekdays(from, today.AddDays(-1), 160m).Length, "older and zero closes are dropped");
        bars.Should().OnlyContain(b => b.Provider == MarketProviders.Polygon && b.Date >= from);
        bars[^1].Date.Should().Be(today.AddDays(-1));

        // A worker restarted later the same day finds closes that reach yesterday fresh.
        polygon.Calls.Clear();
        world.Clock.Advance(TimeSpan.FromHours(6));
        (await PassAsync(world, finnhub, polygon, s => s.RefreshHistoryAsync(skipFresh: true, default))).Should().Be(new MarketSyncPass(0, n - 1, 1));
        polygon.Calls.Should().NotContain(c => c.StartsWith("candles ABBV "));

        // The next daily pass asks again although the stored closes reach its yesterday: today's close may be out.
        world.Clock.Advance(TimeSpan.FromHours(18));
        polygon.Candles["ABBV"] = Candles.Daily([.. Candles.Weekdays(from, today, 160m)]);
        (await PassAsync(world, finnhub, polygon, s => s.RefreshHistoryAsync(skipFresh: false, default))).Should().Be(new MarketSyncPass(1, n - 1, 0));
        (await BarsAsync(world, "ABBV"))[^1].Date.Should().Be(today);
        bars = await BarsAsync(world, "ABBV");

        // Two days on, a failed request keeps the stored closes.
        world.Clock.Advance(TimeSpan.FromDays(2));
        polygon.Candles["ABBV"] = null;
        (await PassAsync(world, finnhub, polygon, s => s.RefreshHistoryAsync(skipFresh: false, default))).Failed.Should().Be(n);
        (await BarsAsync(world, "ABBV")).Should().HaveCount(bars.Count);

        // A good response replaces the window (adjusted closes after a split, say).
        polygon.Candles["ABBV"] = Candles.Daily((today, 80m), (today.AddDays(1), 81m));
        await PassAsync(world, finnhub, polygon, s => s.RefreshHistoryAsync(skipFresh: false, default));
        (await BarsAsync(world, "ABBV")).Select(b => (b.Date, b.Close)).Should().Equal((today, 80m), (today.AddDays(1), 81m));
    }

    [PostgresFact]
    public async Task DailyCloses_ComeFromFinnhub_WithoutPolygon_AndNotAtAllWithoutEither()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var finnhub = new FakeFinnhub();
        var polygon = new FakePolygon { IsConfigured = false };
        var today = world.Today;
        finnhub.Candles["AMGN"] = Candles.Daily((today.AddDays(-2), 300m), (today.AddDays(-1), 305m));
        var n = await InUseAsync(world);

        (await PassAsync(world, finnhub, polygon, s => s.RefreshHistoryAsync(skipFresh: true, default))).Should().Be(new MarketSyncPass(1, n - 1, 0));

        polygon.Calls.Should().BeEmpty();
        (await BarsAsync(world, "AMGN")).Should().OnlyContain(b => b.Provider == MarketProviders.Finnhub).And.HaveCount(2);

        finnhub.IsConfigured = false;
        finnhub.Calls.Clear();
        (await PassAsync(world, finnhub, polygon, s => s.RefreshHistoryAsync(skipFresh: false, default))).Should().Be(new MarketSyncPass(0, 0, 0));
        finnhub.Calls.Should().BeEmpty();
    }

    [PostgresFact]
    public async Task OnlyIssuersLinkedToARecordOrFollowed_AreAskedFor()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using (var db = world.Context())
        {
            db.Issuers.Add(new Issuer("ZZQQ", "Nasdaq", "Nothing Linked Inc.", "https://example.org/issuers", ["Nothing Linked Inc."]));
            await db.SaveChangesAsync();
        }
        var finnhub = new FakeFinnhub();
        var polygon = new FakePolygon();
        await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default));
        finnhub.Calls.Should().NotContain("quote ZZQQ", "no record names it and nobody follows it");
        finnhub.Calls.Should().Contain("quote ABBV");

        await using (var db = world.Context())
        {
            db.Follows.Add(Follow.Create(Guid.NewGuid(), Guid.NewGuid(), FollowKind.Company, "ZZQQ", "Nothing Linked Inc.", world.Clock.GetUtcNow()));
            await db.SaveChangesAsync();
        }
        finnhub.Calls.Clear();
        await PassAsync(world, finnhub, polygon, s => s.RefreshQuotesAsync(default));
        finnhub.Calls.Should().Contain("quote ZZQQ", "someone follows it");
        await PassAsync(world, finnhub, polygon, s => s.RefreshHistoryAsync(skipFresh: false, default));
        polygon.Calls.Should().Contain(c => c.StartsWith("candles ZZQQ "));
    }

    /// <summary>The issuers the passes ask for: those linked to a stored record (nobody follows anything here).</summary>
    private static async Task<int> InUseAsync(ExploreWorld world)
    {
        await using var db = world.Context();
        var n = await db.DevelopmentIssuers.Select(i => i.Symbol).Distinct().CountAsync();
        n.Should().BeLessThan(await db.Issuers.CountAsync(), "the directory lists companies no bundled record names");
        return n;
    }

    private static async Task<MarketSyncPass> PassAsync(ExploreWorld world, FakeFinnhub finnhub, FakePolygon polygon,
        Func<MarketDataSync, Task<MarketSyncPass>> pass)
    {
        await using var db = world.Context();
        return await pass(new MarketDataSync(db, finnhub, polygon, world.Clock));
    }

    private static async Task<MarketQuote> QuoteAsync(ExploreWorld world, string symbol)
    {
        await using var db = world.Context();
        return await db.MarketQuotes.AsNoTracking().SingleAsync(q => q.Symbol == symbol);
    }

    private static async Task<List<MarketBar>> BarsAsync(ExploreWorld world, string symbol)
    {
        await using var db = world.Context();
        return await db.MarketBars.AsNoTracking().Where(b => b.Symbol == symbol).OrderBy(b => b.Date).ToListAsync();
    }
}
