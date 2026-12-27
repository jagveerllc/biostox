using Biostox.Application.Ingestion;
using Biostox.Application.Markets;
using Biostox.Domain.Markets;
using Biostox.Infrastructure.MarketData;
using FluentAssertions;
using Biostox.Tests.Explore;
using Biostox.Tests.Ingestion;
using Biostox.Tests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Biostox.Tests.Markets;

public sealed class CompanyFactsTests
{
    private const string Cik = "0001551152";
    private static readonly DateOnly Today = new(2026, 11, 1);

    private const string Sample = """
        {
          "cik":1551152,
          "facts":{"us-gaap":{
            "CashAndCashEquivalentsAtCarryingValue":{"units":{"USD":[
              {"val":90,"end":"2025-12-31","filed":"2026-02-15","accn":"0001551152-26-000001","form":"10-K"},
              {"val":80,"end":"2025-12-31","filed":"2026-03-01","accn":"0001551152-26-000002","form":"10-K/A"},
              {"val":100,"end":"2027-12-31","filed":"2028-03-01","accn":"0001551152-28-000002","form":"10-K"},
              {"val":123,"end":"2026-06-30","filed":"2026-08-01","accn":"../untrusted","form":"10-Q"}
            ]}},
            "ResearchAndDevelopmentExpense":{"units":{"EUR":[
              {"val":8,"start":"2026-01-01","end":"2026-06-30","filed":"2026-08-01","accn":"0001551152-26-000003","form":"10-Q"},
              {"val":3,"start":"2026-04-01","end":"2026-06-30","filed":"2026-08-01","accn":"0001551152-26-000003","form":"10-Q"}
            ]}},
            "NetCashProvidedByUsedInOperatingActivities":{"units":{"USD":[
              {"val":-4,"start":"2026-01-01","end":"2026-06-30","filed":"2026-08-01","accn":"0001551152-26-000003","form":"10-Q"}
            ]}}
          }}
        }
        """;

    [Fact]
    public void PreservesTheFilingUnitsAndPeriodAndOnlyReplacesTheSamePeriod()
    {
        var facts = SecCompanyFacts.Parse(Sample, Cik, Today);
        facts.Should().HaveCount(4);
        var cash = facts.Single(f => f.Metric == "cash");
        cash.Value.Should().Be(80);
        Application.Tools.CompareCompaniesTool.Period(cash).Should().Be("As of 2025-12-31");
        facts.Where(f => f.Currency == "EUR").Select(Application.Tools.CompareCompaniesTool.Period)
            .Should().Equal("2026-01-01 – 2026-06-30", "2026-04-01 – 2026-06-30");
        cash.SourceUrl.Should().Be("https://www.sec.gov/Archives/edgar/data/1551152/000155115226000002/0001551152-26-000002-index.htm");
        facts.Where(f => f.Currency == "EUR").Select(f => f.Value).Should().Equal(8, 3);
        facts.Single(f => f.Metric == "operatingCashFlow").Value.Should().Be(-4);
    }

    [Fact]
    public void RejectsAMismatchedFiler()
    {
        var read = () => SecCompanyFacts.Parse(Sample, "0000000001", Today);
        read.Should().Throw<SourceFetchException>();
    }

    [Fact]
    public void TheFdaCalendarRequiresAnExactCikAndKeepsTheTwoBooksSeparate()
    {
        RegulatoryCalendar.For(null).Items.Should().BeEmpty();
        RegulatoryCalendar.For("ABBV").Items.Should().BeEmpty();
        var calendar = RegulatoryCalendar.For(Cik);
        calendar.Items.Should().Contain(e => e.Application == "BLA 761384" && e.Kind == "Biologic approval" && e.Name == "Emrelis");
        calendar.Items.Should().Contain(e => e.Application.StartsWith("NDA ") && e.Kind == "Listed patent expiry");
        calendar.Items.Should().OnlyContain(e => e.Products.Length > 0 && e.Date >= calendar.Since);
        calendar.Items.Select(e => e.Date).Should().BeInAscendingOrder();
        calendar.Items.Should().OnlyHaveUniqueItems(e => new { e.Date, e.Application, e.Name, e.Kind });
        RegulatoryCalendar.For("0000059478").Items.Should().ContainSingle(e => e.Application == "NDA 213246" && e.Date == new DateOnly(2027, 5, 8))
            .Which.Detail.Should().Be("ODE-301, ODE-302, ODE-303");
    }

    [PostgresFact]
    public async Task OneFailingFilerIsRetriedLater_WithoutHoldingBackTheOthers()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using var db = world.Context();
        await using var services = new ServiceCollection().BuildServiceProvider();
        var attempt = 0;
        var (client, handler) = Recorded.Client(_ => ++attempt == 1 ? throw new TaskCanceledException() : Recorded.Status(System.Net.HttpStatusCode.NotFound));
        var worker = new CompanyFactsWorker(services.GetRequiredService<IServiceScopeFactory>(), client,
            Recorded.Options(o => o.Sources.Sec.UserAgent = "Biostox Test contact@example.org"), world.Clock, NullLogger<CompanyFactsWorker>.Instance);

        var wait = await worker.RefreshAsync(db, default);

        wait.Should().Be(TimeSpan.FromMinutes(15));
        var filers = handler.Requests.Count;
        filers.Should().BeGreaterThan(1);
        (await db.Set<CompanyFactCache>().CountAsync()).Should().Be(filers - 1);
        world.Clock.Advance(wait);
        await worker.RefreshAsync(db, default);
        handler.Requests.Should().HaveCount(filers + 1, "only the filer that failed is still due");
        handler.Requests[^1].RequestUri.Should().Be(handler.Requests[0].RequestUri);
    }

    [PostgresTheory]
    [InlineData(System.Net.HttpStatusCode.InternalServerError, null, CompanyFactsWorker.MaxFailuresInARow, 5)]
    [InlineData(System.Net.HttpStatusCode.TooManyRequests, null, 1, 5)]
    [InlineData(System.Net.HttpStatusCode.Forbidden, null, 1, 5)]
    [InlineData(System.Net.HttpStatusCode.ServiceUnavailable, 12, 1, 12)]
    [InlineData(System.Net.HttpStatusCode.ServiceUnavailable, 100 * 24 * 60, 1, 24 * 60)]
    public async Task AServerThatIsDownOrRefuses_StopsTheRun(System.Net.HttpStatusCode status, int? retryAfter, int filers, int waitMinutes)
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using var db = world.Context();
        await using var services = new ServiceCollection().BuildServiceProvider();
        var (client, handler) = Recorded.Client(_ => Recorded.Status(status, retryAfter: retryAfter is { } m ? TimeSpan.FromMinutes(m) : null));
        var worker = new CompanyFactsWorker(services.GetRequiredService<IServiceScopeFactory>(), client,
            Recorded.Options(o => o.Sources.Sec.UserAgent = "Biostox Test contact@example.org"), world.Clock, NullLogger<CompanyFactsWorker>.Instance);

        (await worker.RefreshAsync(db, default)).Should().Be(TimeSpan.FromMinutes(waitMinutes));

        handler.Requests.Select(r => r.RequestUri).Distinct().Should().HaveCount(filers);
        (await db.Set<CompanyFactCache>().AnyAsync()).Should().BeFalse();
    }

    [PostgresFact]
    public async Task StoresOnlyMatchingFilersAndKeepsGoodValuesAfterAFailure()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using var db = world.Context();
        await using var services = new ServiceCollection().BuildServiceProvider();
        var good = true;
        var (client, handler) = Recorded.Client(request => good && request.RequestUri!.AbsolutePath.EndsWith($"CIK{Cik}.json", StringComparison.Ordinal)
            ? Recorded.Ok(Sample)
            : Recorded.Status(System.Net.HttpStatusCode.NotFound));
        var options = Recorded.Options(o => o.Sources.Sec.UserAgent = "Biostox Test contact@example.org");
        var worker = new CompanyFactsWorker(services.GetRequiredService<IServiceScopeFactory>(), client,
            options, world.Clock, NullLogger<CompanyFactsWorker>.Instance);
        await worker.RefreshAsync(db, default);
        var reader = new CompanyFactsReader(db);
        var result = await reader.GetAsync("ABBV", default);
        result!.Facts.Should().HaveCount(4);
        result.Events.Should().NotBeEmpty();
        handler.Requests.Should().OnlyContain(r => r.Headers.UserAgent.ToString().Contains("contact@example.org"));
        var firstPass = handler.Requests.Count;
        firstPass.Should().BeGreaterThan(1, "the other linked filers answer 404");

        // Filers SEC doesn't have are checked too: a second pass in the same interval downloads nothing.
        await worker.RefreshAsync(db, default);
        handler.Requests.Should().HaveCount(firstPass);

        good = false;
        world.Clock.Advance(TimeSpan.FromDays(1));
        await worker.RefreshAsync(db, default);
        handler.Requests.Should().HaveCount(2 * firstPass);
        var stale = await reader.GetAsync("ABBV", default);
        stale!.RefreshedAt.Should().Be(result.RefreshedAt);
        stale.Facts.Should().BeEquivalentTo(result.Facts);
        var missing = await db.Set<CompanyFactCache>().AsNoTracking().Where(c => c.Cik != Cik).ToListAsync();
        missing.Should().NotBeEmpty().And.OnlyContain(c => c.RefreshedAt == null && c.Facts == "[]" && c.CheckedAt == world.Clock.GetUtcNow());
    }
}
