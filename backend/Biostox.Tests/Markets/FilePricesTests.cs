using System.IO.Compression;
using System.Net;
using System.Text;
using Biostox.Application.Markets;
using Biostox.Domain.Markets;
using Biostox.Infrastructure.Iex;
using Biostox.Infrastructure.Intelligence;
using Biostox.Infrastructure.MarketData;
using Biostox.Tests.Explore;
using Biostox.Tests.Ingestion;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;

namespace Biostox.Tests.Markets;

/// <summary>Prices from IEX's and the SEC's files, on PostgreSQL with files made here.</summary>
public sealed class FilePricesTests
{
    private const string Contact = "Example Labs admin@example.org";

    // The world's clock says Wednesday, 25 November 2026.
    private static readonly DateOnly Tuesday = new(2026, 11, 24);
    private static readonly DateOnly Monday = new(2026, 11, 23);

    [PostgresFact]
    public async Task IexDays_AreStoredOnce_ForEveryListedCompany_AndAMissingFileIsLeftForLater()
    {
        await using var world = await ExploreWorld.CreateAsync();
        world.Today.Should().Be(Tuesday.AddDays(1));
        var files = new Dictionary<DateOnly, IexCapture>
        {
            [Tuesday] = new IexCapture().Trade("ABBV", 228m).Trade("MRNA", 30.5m).Trade("AAPL", 300m).Close()
        };

        (await RunAsync(world, files, p => p.MissingDaysAsync(default))).Should().Equal(
            [Tuesday, Monday, new(2026, 11, 20), new(2026, 11, 19), new(2026, 11, 18), new(2026, 11, 17)], "weekends have no file");
        (await RunAsync(world, files, p => p.AddDayAsync(Tuesday, default))).Should().Be(2, "AAPL isn't a company here");
        (await RunAsync(world, files, p => p.AddDayAsync(Monday, default))).Should().Be(0, "IEX has no file for it");

        (await BarsAsync(world, "ABBV")).Should().BeEquivalentTo([new { Date = Tuesday, Close = 228m, Provider = MarketProviders.Iex }]);
        (await RunAsync(world, files, p => p.MissingDaysAsync(default))).Should().NotContain(Tuesday).And.Contain(Monday);
        await using var db = world.Context();
        var history = await new MarketReader(db).HistoryAsync("ABBV", 6, default);
        history.Provider.Should().Be("IEX");
        history.Bars.Should().Equal(new MarketBarView(Tuesday, 228m));
    }

    [PostgresFact]
    public async Task AFileWithoutOurCompanies_IsAnError_AndStoresNothing()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var files = new Dictionary<DateOnly, IexCapture> { [Tuesday] = new IexCapture().Trade("AAPL", 300m).Close() };

        var add = () => RunAsync(world, files, p => p.AddDayAsync(Tuesday, default));

        await add.Should().ThrowAsync<InvalidDataException>();
        await using var db = world.Context();
        (await db.MarketBars.AnyAsync()).Should().BeFalse();
    }

    [PostgresFact]
    public async Task TheSecsClosingPrices_FillTheOtherDays_AndAreAskedForOnce()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var files = new Dictionary<DateOnly, IexCapture> { [Tuesday] = new IexCapture().Trade("ABBV", 228m).Close() };
        await RunAsync(world, files, p => p.AddDayAsync(Tuesday, default));
        await AddAsync(world, new MarketBar("ABBV", new(2026, 11, 3), 221m, MarketProviders.Iex));
        List<string> asked = [];
        HttpResponseMessage Sec(HttpRequestMessage request)
        {
            asked.Add(request.RequestUri!.ToString());
            request.Headers.UserAgent.ToString().Should().Be(Contact);
            return request.RequestUri.ToString().EndsWith("/cnsfails202611a.zip", StringComparison.Ordinal)
                ? Zip("""
                    SETTLEMENT DATE|CUSIP|SYMBOL|QUANTITY (FAILS)|DESCRIPTION|PRICE
                    20261102|00287Y109|ABBV|12|ABBVIE INC COM|219.00
                    20261103|00287Y109|ABBV|10|ABBVIE INC COM|220.10
                    20261104|00287Y109|ABBV|10|ABBVIE INC COM|220.90
                    20261105|00287Y109|ABBV|10|ABBVIE INC COM|.
                    20261105|037833100|AAPL|10|APPLE INC COM|300.00
                    20261106|00287Y109|ABBV|7|ABBVIE INC COM|222.35
                    Trailer record count 6
                    Trailer total quantity of shares 59
                    """)
                : Recorded.Status(HttpStatusCode.NotFound);
        }

        (await RunAsync(world, files, p => p.AddFiledClosesAsync(default), Sec)).Should().Be(2);

        // A price is the close of the trading day before; that of the file's first day is in the file before it.
        (await BarsAsync(world, "ABBV")).Select(b => (b.Date, b.Close, b.Provider)).Should().Equal(
            (new(2026, 11, 2), 220.10m, MarketProviders.Sec), (new(2026, 11, 3), 221m, MarketProviders.Iex),
            (new(2026, 11, 5), 222.35m, MarketProviders.Sec), (Tuesday, 228m, MarketProviders.Iex));
        asked.Should().Equal(new[] { "202605b", "202606a", "202606b", "202607a", "202607b", "202608a", "202608b", "202609a", "202609b", "202610a", "202610b",
            "202611a", "202611b" }.Select(f => $"https://www.sec.gov/files/data/fails-deliver-data/cnsfails{f}.zip"));
        await using (var db = world.Context())
            (await new MarketReader(db).HistoryAsync("ABBV", 6, default)).Provider.Should().Be("IEX and SEC");

        asked.Clear();
        (await RunAsync(world, files, p => p.AddFiledClosesAsync(default), Sec)).Should().Be(0);
        asked.Should().HaveCount(12).And.NotContain(u => u.Contains("202611a"));
        asked.Clear();
        (await RunAsync(world, files, p => p.AddFiledClosesAsync(default), Sec, contact: "")).Should().Be(0);
        asked.Should().BeEmpty("the SEC wants to know who asks");
    }

    [PostgresFact]
    public async Task PricesBeforeAReverseSplit_AndOlderThanTheCharts_AreDropped()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await AddAsync(world,
            new MarketBar("ABBV", new(2026, 5, 1), 180m, MarketProviders.Sec),
            new MarketBar("ABBV", new(2026, 11, 20), 57.01m, MarketProviders.Iex),
            new MarketBar("MRNA", new(2026, 11, 19), 1.1m, MarketProviders.Sec),
            new MarketBar("MRNA", new(2026, 11, 20), 1m, MarketProviders.Iex));
        var files = new Dictionary<DateOnly, IexCapture>
        {
            [Tuesday] = new IexCapture().Trade("ABBV", 228m).Trade("MRNA", 9.8m).Close()
        };

        await RunAsync(world, files, p => p.AddDayAsync(Tuesday, default));

        (await BarsAsync(world, "ABBV")).Select(b => b.Close).Should().Equal(57.01m, 228m);
        (await BarsAsync(world, "MRNA")).Select(b => b.Close).Should().Equal(9.8m);
    }

    [PostgresTheory]
    [InlineData(null, null, false, "")]
    [InlineData("key", null, false, "Finnhub quote, Finnhub")]
    [InlineData("key", "key", false, "Finnhub quote, Finnhub, Polygon")]
    [InlineData(null, null, true, "IEX, SEC")]
    [InlineData("key", null, true, "Finnhub quote, IEX, SEC")]
    [InlineData(null, "key", true, "Polygon")]
    public async Task PricesOfProvidersNoLongerInUse_AreDeleted(string? finnhub, string? polygon, bool iex, string kept)
    {
        await using var world = await ExploreWorld.CreateAsync();
        await AddAsync(world,
            new MarketBar("ABBV", new(2026, 11, 17), 1m, MarketProviders.Finnhub), new MarketBar("ABBV", new(2026, 11, 18), 1m, MarketProviders.Iex),
            new MarketBar("ABBV", new(2026, 11, 19), 1m, MarketProviders.Polygon), new MarketBar("ABBV", new(2026, 11, 20), 1m, MarketProviders.Sec));
        await using var db = world.Context();
        db.MarketQuotes.Add(new MarketQuote("ABBV", 1m, 0, 0, "USD", world.Clock.GetUtcNow(), MarketProviders.Finnhub, world.Clock.GetUtcNow()));
        await db.SaveChangesAsync();
        var settings = new MarketDataSettings(Options.Create(new FinnhubOptions { ApiKey = finnhub ?? "" }),
            Options.Create(new PolygonOptions { ApiKey = polygon ?? "" }), Options.Create(new IexOptions { Enabled = iex }));

        await new MarketDataSync(db, new FakeFinnhub(), new FakePolygon(), world.Clock).ForgetUnusedAsync(settings, default);

        var left = await db.MarketQuotes.Select(q => q.Provider + " quote").ToListAsync();
        left.AddRange(await db.MarketBars.OrderBy(b => b.Provider).Select(b => b.Provider).ToListAsync());
        string.Join(", ", left).Should().Be(kept);
    }

    private static async Task<T> RunAsync<T>(ExploreWorld world, Dictionary<DateOnly, IexCapture> files, Func<FilePrices, Task<T>> run,
        Func<HttpRequestMessage, HttpResponseMessage>? sec = null, string contact = Contact)
    {
        await using var db = world.Context();
        var iex = Recorded.Clients(new FakeHttpMessageHandler(request =>
            files.FirstOrDefault(f => request.RequestUri!.ToString() ==
                $"https://marketdata.iex.io/equities/pcaps/{f.Key:yyyy}/{f.Key:MM}/{f.Key:yyyyMMdd}_IEXTP1_TOPS1.6.pcap.gz").Value?.Response()
            ?? Recorded.Status(HttpStatusCode.NotFound)));
        var (sources, _) = Recorded.Client(sec ?? (_ => Recorded.Status(HttpStatusCode.NotFound)));
        return await run(new FilePrices(db, new IexClient(iex, Options.Create(new IexOptions { Enabled = true })), sources,
            Recorded.Options(o => o.Sources.Sec.UserAgent = contact), world.Clock));
    }

    private static HttpResponseMessage Zip(string text)
    {
        var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        using (var entry = zip.CreateEntry("cnsfails.txt").Open())
            entry.Write(Encoding.Latin1.GetBytes(text));
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file.ToArray()) };
    }

    private static async Task AddAsync(ExploreWorld world, params MarketBar[] bars)
    {
        await using var db = world.Context();
        db.MarketBars.AddRange(bars);
        await db.SaveChangesAsync();
    }

    private static async Task<List<MarketBar>> BarsAsync(ExploreWorld world, string symbol)
    {
        await using var db = world.Context();
        return await db.MarketBars.AsNoTracking().Where(b => b.Symbol == symbol).OrderBy(b => b.Date).ToListAsync();
    }
}
