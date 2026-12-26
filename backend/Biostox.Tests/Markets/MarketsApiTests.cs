using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Application.Markets;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Markets;

/// <summary>
/// <c>/api/workspaces/{slug}/markets</c> on a migrated, seeded database: issuers with their counts,
/// the worker's cached quotes and closes only when market data is configured, the workspace checks, and no provider
/// call from the request path.
/// </summary>
public sealed class MarketsApiTests
{
    private const string StoredQuote =
        """
        INSERT INTO "MarketQuotes" ("Symbol", "Price", "Change", "ChangePercent", "Currency", "AsOf", "Provider", "RefreshedAt")
        VALUES ('ABBV', 228.5, 1.25, 0.55, 'USD', '2026-11-25T11:55:00Z', 'Finnhub', now());
        INSERT INTO "MarketBars" ("Symbol", "Date", "Close", "Provider")
        SELECT 'ABBV', d::date, 200 + extract(day from d), 'Polygon' FROM generate_series('2026-09-01'::date, '2026-11-24'::date, '1 day') d;
        """;

    [PostgresFact]
    public async Task WithoutMarketData_CompaniesHaveCountsAndNoPrices_WhateverIsStored()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        using var alice = factory.SignedIn("Alice");
        using var bob = factory.SignedIn("Bob");
        var slug = await PersonalAsync(alice);
        await database.ExecuteAsync(StoredQuote);

        var list = await OkAsync(await alice.GetAsync($"/api/workspaces/{slug}/markets"));
        var companies = list.EnumerateArray().ToList();
        companies.Should().HaveCountGreaterThanOrEqualTo(28, "the reviewed issuers are linked to bundled records")
            .And.OnlyContain(c => c.GetProperty("developmentCount").GetInt32() > 0, "issuers no record names have nothing to show");
        companies.Select(c => c.GetProperty("symbol").GetString()).Should().BeInAscendingOrder(StringComparer.Ordinal);
        companies.Should().OnlyContain(c => c.GetProperty("quote").ValueKind == JsonValueKind.Null);
        var abbvie = companies.Single(c => c.GetProperty("symbol").GetString() == "ABBV");
        abbvie.GetProperty("exchange").GetString().Should().Be("NYSE");
        abbvie.GetProperty("name").GetString().Should().Be("AbbVie Inc.");
        abbvie.GetProperty("developmentCount").GetInt32().Should().BeGreaterThan(0);

        var detail = await OkAsync(await alice.GetAsync($"/api/workspaces/{slug}/markets/ABBV?range=1M"));
        detail.GetProperty("issuer").GetProperty("identitySourceUrl").GetString().Should().StartWith("https://www.sec.gov/");
        detail.GetProperty("issuer").GetProperty("currency").GetString().Should().Be("USD");
        detail.GetProperty("issuer").GetProperty("developmentCount").GetInt32().Should().Be(abbvie.GetProperty("developmentCount").GetInt32());
        detail.GetProperty("quote").ValueKind.Should().Be(JsonValueKind.Null);
        detail.GetProperty("bars").ValueKind.Should().Be(JsonValueKind.Null);
        detail.GetProperty("barsProvider").ValueKind.Should().Be(JsonValueKind.Null);

        (await alice.GetAsync($"/api/workspaces/{slug}/markets/ABBV?range=2Y")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await alice.GetAsync($"/api/workspaces/{slug}/markets/ZZZZ")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.GetAsync($"/api/workspaces/{slug}/markets/abbv")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.GetAsync($"/api/workspaces/{slug}/markets/{new string('A', 40)}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // The pipeline reads the store alone, so it answers without market data.
        var pipelineResponse = await alice.GetAsync($"/api/workspaces/{slug}/markets/ABBV/pipeline");
        pipelineResponse.Headers.CacheControl!.ToString().Should().Be("no-store");
        var pipeline = await OkAsync(pipelineResponse);
        pipeline.GetProperty("symbol").GetString().Should().Be("ABBV");
        var kinds = pipeline.GetProperty("kinds").EnumerateArray().ToList();
        kinds.Sum(k => k.GetProperty("count").GetInt32()).Should().Be(abbvie.GetProperty("developmentCount").GetInt32());
        var studyCount = kinds.Where(k => k.GetProperty("kind").GetString() == "ClinicalStudy").Sum(k => k.GetProperty("count").GetInt32());
        pipeline.GetProperty("studyCount").GetInt32().Should().Be(studyCount);
        pipeline.GetProperty("studies").GetArrayLength().Should().Be(Math.Min(studyCount, GetCompanyPipeline.MaxStudies));
        pipeline.GetProperty("upcoming").ValueKind.Should().Be(JsonValueKind.Array);
        pipeline.GetProperty("changes").GetArrayLength().Should().Be(0);
        (await alice.GetAsync($"/api/workspaces/{slug}/markets/ZZZZ/pipeline")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.GetAsync($"/api/workspaces/{slug}/markets/abbv/pipeline")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var fundamentals = await OkAsync(await alice.GetAsync($"/api/workspaces/{slug}/markets/ABBV/fundamentals"));
        fundamentals.GetProperty("facts").GetArrayLength().Should().Be(0);
        fundamentals.GetProperty("events").GetArrayLength().Should().BeGreaterThan(0);
        (await alice.GetAsync($"/api/workspaces/{slug}/markets/ZZZZ/fundamentals")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Someone else's workspace isn't there.
        (await bob.GetAsync($"/api/workspaces/{slug}/markets/ABBV/fundamentals")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bob.GetAsync($"/api/workspaces/{slug}/markets")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bob.GetAsync($"/api/workspaces/{slug}/markets/ABBV")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bob.GetAsync($"/api/workspaces/{slug}/markets/ABBV/pipeline")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task WithMarketData_TheCacheIsServed_AndNoProviderIsCalled()
    {
        var finnhub = new FakeFinnhub();
        var polygon = new FakePolygon();
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database, new Dictionary<string, string?>
        {
            ["Finnhub:ApiKey"] = "not-a-real-key",
            ["Polygon:ApiKey"] = "not-a-real-key"
        }, services =>
        {
            services.AddSingleton<IFinnhubClient>(finnhub);
            services.AddSingleton<IPolygonClient>(polygon);
        });
        using var alice = factory.SignedIn("Alice");
        var slug = await PersonalAsync(alice);
        await database.ExecuteAsync(StoredQuote);

        var response = await alice.GetAsync($"/api/workspaces/{slug}/markets");
        response.Headers.CacheControl!.ToString().Should().Be("no-store");
        var companies = (await OkAsync(response)).EnumerateArray().ToList();
        var quote = companies.Single(c => c.GetProperty("symbol").GetString() == "ABBV").GetProperty("quote");
        quote.GetProperty("price").GetDecimal().Should().Be(228.5m);
        quote.GetProperty("change").GetDecimal().Should().Be(1.25m);
        quote.GetProperty("changePercent").GetDecimal().Should().Be(0.55m);
        quote.GetProperty("currency").GetString().Should().Be("USD");
        quote.GetProperty("asOf").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 11, 25, 11, 55, 0, TimeSpan.Zero));
        quote.GetProperty("provider").GetString().Should().Be("Finnhub");
        companies.Where(c => c.GetProperty("symbol").GetString() != "ABBV")
            .Should().OnlyContain(c => c.GetProperty("quote").ValueKind == JsonValueKind.Null);

        var month = await OkAsync(await alice.GetAsync($"/api/workspaces/{slug}/markets/ABBV?range=1M"));
        month.GetProperty("quote").GetProperty("price").GetDecimal().Should().Be(228.5m);
        month.GetProperty("barsProvider").GetString().Should().Be("Polygon");
        var bars = month.GetProperty("bars").EnumerateArray().ToList();
        bars.First().GetProperty("date").GetString().Should().Be("2026-10-24", "a month back from the latest close");
        bars.Last().GetProperty("date").GetString().Should().Be("2026-11-24");
        bars.Last().GetProperty("close").GetDecimal().Should().Be(224m);
        (await OkAsync(await alice.GetAsync($"/api/workspaces/{slug}/markets/ABBV"))).GetProperty("bars").GetArrayLength()
            .Should().Be(85, "6M by default holds everything stored");

        var none = await OkAsync(await alice.GetAsync($"/api/workspaces/{slug}/markets/AMGN?range=3M"));
        none.GetProperty("quote").ValueKind.Should().Be(JsonValueKind.Null);
        none.GetProperty("bars").GetArrayLength().Should().Be(0);
        none.GetProperty("barsProvider").ValueKind.Should().Be(JsonValueKind.Null);

        finnhub.Calls.Should().BeEmpty("the request path reads only the cache");
        polygon.Calls.Should().BeEmpty();
    }

    [PostgresFact]
    public async Task ConfiguredIssuers_ApplyWhereMigrationsRun()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database, new Dictionary<string, string?>
        {
            ["Markets:Issuers:0:Symbol"] = "9995.HK",
            ["Markets:Issuers:0:Exchange"] = "HKEX",
            ["Markets:Issuers:0:Name"] = "RemeGen Co., Ltd.",
            ["Markets:Issuers:0:IdentitySourceUrl"] = "https://www.hkexnews.hk/",
            ["Markets:Issuers:0:Aliases:0"] = "RemeGen Co., Ltd."
        });
        using var alice = factory.SignedIn("Alice");
        var slug = await PersonalAsync(alice);

        var companies = (await OkAsync(await alice.GetAsync($"/api/workspaces/{slug}/markets"))).EnumerateArray().ToList();

        companies.Select(c => c.GetProperty("symbol").GetString()).Should().Contain(["9995.HK", "ABBV", "AZN", "VRTX"]);
        companies.Should().OnlyContain(c => c.GetProperty("developmentCount").GetInt32() > 0);
        var remegen = companies.Single(c => c.GetProperty("symbol").GetString() == "9995.HK");
        remegen.GetProperty("developmentCount").GetInt32().Should().Be(2);
        var query = await OkAsync(await alice.PostAsJsonAsync($"/api/workspaces/{slug}/explore/query", new { company = "9995.HK", since = "all" }));
        query.GetProperty("total").GetInt32().Should().Be(2);
    }

    private static BiostoxApiFactory Factory(TemporaryDatabase database, Dictionary<string, string?>? settings = null,
        Action<IServiceCollection>? services = null) =>
        new(settings, services, database);

    private static async Task<string> PersonalAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/workspaces")).EnumerateArray()
        .Single(w => w.GetProperty("kind").GetString() == "Personal").GetProperty("slug").GetString()!;

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }
}
