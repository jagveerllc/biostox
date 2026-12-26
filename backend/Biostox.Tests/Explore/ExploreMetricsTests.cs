using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Biostox.Tests.Explore;

public sealed class ExploreMetricsTests
{
    [PostgresFact]
    public async Task Series_CoversAllPagesAndCountsEachDevelopmentOncePerGroup()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using var db = world.Context();
        using var cache = new ExploreMetricsCache();
        var metrics = new ExploreMetricsReader(db, cache);
        var criteria = await world.CriteriaAsync(db, new ExploreFilters());
        var reader = ExploreWorld.Reader(db);
        var counts = await reader.CountsAsync(criteria, default);
        foreach (var lens in new[] { "body", "globe", "markets", "network", "domains" })
        {
            var series = await metrics.ReadAsync(criteria, lens, world.Today, default);
            var full = series.Full!;
            full.Summary.Activity.Should().BeGreaterThan(0);
            series.Periods.Should().HaveCountGreaterThan(1).And.HaveCountLessThanOrEqualTo(QueryExploreMetrics.MaxPeriods);
            series.Periods.Sum(p => p.Summary.Activity).Should().Be(full.Summary.Activity);
            series.Periods.First().From.Should().Be(full.From);
            series.Periods.Last().Through.Should().Be(full.Through);
            series.Periods.Zip(series.Periods.Skip(1)).Should().OnlyContain(p => p.First.Through.AddDays(1) == p.Second.From);
            full.Values.Should().OnlyHaveUniqueItems(v => v.Key);
            full.Values.Sum(s => s.Activity).Should().BeGreaterThanOrEqualTo(full.Summary.Activity);
            if (lens == "body")
            {
                full.Summary.Activity.Should().Be(counts.Facets.Lenses["body"]);
                full.Values.Single(v => v.Key == "heart").Activity.Should().Be(counts.Facets.Structures["heart"]);
            }
            if (lens == "markets")
            {
                full.Summary.Companies.Should().Be(counts.Facets.Companies.Count);
                full.Values.Should().OnlyContain(v => v.Companies >= 1, "a record can also name other issuers");
            }
            if (lens == "globe")
            {
                var places = await reader.PlacesAsync(criteria, QueryPlaces.MaxCells, default);
                full.Summary.Activity.Should().Be(places.Located);
                full.Values.ToDictionary(x => x.Key, x => x.Activity).Should()
                    .BeEquivalentTo(places.Cells.ToDictionary(x => x.Key, x => x.Count));
            }
            if (lens == "network")
                full.Values.Should().HaveCountGreaterThan(50);
            (await metrics.ReadAsync(criteria, lens, world.Today, default)).Should().BeSameAs(series);
        }
    }

    [PostgresFact]
    public async Task NetworkIncludesPreprintsWithoutSubjectsInTheSummaryAndTimeline()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using var db = world.Context();
        const string doi = "10.1101/2026.11.20.123456";
        var preprint = new DevelopmentDraft(DevelopmentIds.Preprint("biorxiv", doi), DevelopmentKind.Preprint,
            "Study without a named institution", "Preprint", $"https://www.biorxiv.org/content/{doi}v1",
            "bioRxiv", "biorxiv", doi, world.Today, new(), new DraftEvidence("Preprint", "EditorialSummary", "title"),
            "Metadata only", [], []);
        var write = await world.Writer(db).UpsertAsync([new(preprint, DevelopmentClassification.None)]);
        write.Inserted.Should().Be(1);

        using var cache = new ExploreMetricsCache();
        var reader = new ExploreMetricsReader(db, cache);
        var criteria = await world.CriteriaAsync(db, new ExploreFilters(Since: "all"));
        var series = await reader.ReadAsync(criteria, "network", world.Today, default);
        series.Full!.Summary.Activity.Should().Be(1);
        series.Full.Values.Should().BeEmpty();
        var day = series.Periods.Should().ContainSingle().Which;
        day.From.Should().Be(world.Today);
        day.Summary.Activity.Should().Be(1);
        day.Values.Should().BeEmpty();
        (await reader.ReadAsync(criteria, "markets", world.Today, default)).Full.Should().BeNull();
    }

    [PostgresFact]
    public async Task Awards_SeparateAgencyAmountsFromMissingValuesAndFilterScope()
    {
        await using var world = await ExploreWorld.CreateAsync();
        await using var db = world.Context();
        using var cache = new ExploreMetricsCache();
        var reader = new ExploreMetricsReader(db, cache);
        var filters = await world.CriteriaAsync(db, new ExploreFilters(Kinds: ["ResearchAward"]));
        await db.Database.ExecuteSqlRawAsync("""
            UPDATE "Developments" SET "Facts" = jsonb_build_object('amount',0)
            WHERE "Id" = (SELECT min("Id") FROM "Developments" WHERE "SourceKey"='nih');
            UPDATE "Developments" SET "Facts" = jsonb_build_object('amount',1234.50)
            WHERE "Id" = (SELECT min("Id") FROM "Developments" WHERE "SourceKey"='nsf');
            """);
        var series = await reader.ReadAsync(filters, "network", world.Today, default);
        var summary = series.Full!.Summary;
        summary.Activity.Should().Be(summary.Awards);
        summary.NihReported.Should().Be(1);
        summary.NsfReported.Should().Be(1);
        summary.NihUsd.Should().Be(0m);
        summary.NsfUsd.Should().Be(1234.50m);
        series.Periods.Should().Contain(f => f.Summary.NihReported == 0 && f.Summary.NihUsd == null);
        (await reader.ReadAsync(filters with { Query = "nothingheretoseeatall" }, "network", world.Today, default))
            .Full.Should().BeNull();
    }

    [PostgresFact]
    public async Task Metrics_RequireWorkspaceAndValidateLensAndFilters()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(new Dictionary<string, string?>
        {
            ["App:PublicUrl"] = "https://biostox.example"
        }, database: database);
        var client = factory.SignedIn();
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        var url = $"/api/workspaces/{slug}/explore/metrics";
        var request = new { lens = "body", structure = "heart", since = "all" };
        var response = await client.PostAsJsonAsync(url, request);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var series = await response.Content.ReadFromJsonAsync<MetricSeries>();
        series!.Full!.Summary.Activity.Should().Be(series.Full.Values.Single(v => v.Key == "heart").Activity);
        (await client.PostAsJsonAsync("/api/workspaces/unknown/explore/metrics", request)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync(url, new { lens = "unknown" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync(url, new { lens = "body", since = "1day" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
