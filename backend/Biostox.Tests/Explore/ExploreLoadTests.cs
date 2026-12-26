using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using System.Diagnostics;
using Biostox.Application.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Biostox.Tests.Explore;

/// <summary>
/// The Explore performance check on a generated store. The suite runs it on a small store to check the generator and the
/// measurement; set <c>BIOSTOX_EXPLORE_LOAD=250000</c> to measure at full size, which also asserts the bar: the first
/// page with facets and no filters (the default window, all time) under 800 ms, a later page with filters under
/// 300 ms, and the globe's places under 800 ms. The 90-day filter, Network's subjects, funding and a quarter are measured too. Each figure
/// is the median of three runs after one warm-up.
/// </summary>
public sealed class ExploreLoadTests(ITestOutputHelper output)
{
    private const string LoadVariable = "BIOSTOX_EXPLORE_LOAD";

    [PostgresFact]
    public async Task GeneratedStore_MeetsTheExplorePerformanceBar()
    {
        var count = int.TryParse(Environment.GetEnvironmentVariable(LoadVariable), out var n) ? n : 3000;
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var generation = Stopwatch.StartNew();
        await ExploreDataGenerator.GenerateAsync(world.Database.ConnectionString, count, world.Clock.GetUtcNow());
        output.WriteLine($"Generated {count:N0} developments in {generation.Elapsed.TotalSeconds:N0} s");

        await using var db = world.Context();
        var reader = ExploreWorld.Reader(db);
        var freshness = new ExploreFreshnessReader(new BundledSourceRegistry(), reader);
        var defaults = await world.CriteriaAsync(db, new ExploreFilters());
        var recent = await world.CriteriaAsync(db, new ExploreFilters(Since: "90d"));
        var filtered = await world.CriteriaAsync(db, new ExploreFilters(Since: "all", Structure: "heart", Domains: ["biopharma"], Q: "antibody"));
        var firstFiltered = await reader.PageAsync(filtered, false, null, 50, default);
        firstFiltered.Items.Should().NotBeEmpty().And.OnlyContain(i => i.StructureIds.Contains("heart") && i.Domains.Contains("biopharma"));
        var cursor = firstFiltered.HasMore ? new ExploreCursor(firstFiltered.Items[^1].Date, firstFiltered.Items[^1].Id, 0, 50) : null;

        async Task<ExploreCounts> FirstPage(ExploreCriteria criteria)
        {
            await reader.PageAsync(criteria, false, null, 50, default);
            await freshness.ReadAsync(default);
            return await reader.CountsAsync(criteria, default);
        }

        var (defaultQuery, defaultCounts) = await MeasureAsync(() => FirstPage(defaults));
        var (recentQuery, recentCounts) = await MeasureAsync(() => FirstPage(recent));
        var (filteredPage, _) = await MeasureAsync(() => reader.PageAsync(filtered, false, cursor, 50, default));
        var (bestPage, _) = await MeasureAsync(() => reader.PageAsync(filtered, true, null, 50, default));
        var (defaultPlaces, places) = await MeasureAsync(() => reader.PlacesAsync(defaults, QueryPlaces.MaxCells, default));
        var (recentPlaces, _) = await MeasureAsync(() => reader.PlacesAsync(recent, QueryPlaces.MaxCells, default));
        var (subjects, _) = await MeasureAsync(() => reader.SubjectsAsync(defaults, null, null, 0, 50, default));
        var (recentSubjects, _) = await MeasureAsync(() => reader.SubjectsAsync(recent, null, null, 0, 50, default));

        var awards = await QueryFunding.CriteriaAsync(new ExploreFilters(), reader, world.Clock.GetUtcNow(), default);
        var (allFunding, funding) = await MeasureAsync(() => reader.FundingAsync(awards, FundingSort.Awards, QueryFunding.MaxLimit, default));

        var (window, all) = await QuarterWindow.ResolveAsync(new ExploreFilters(), reader, world.Clock.GetUtcNow(), default);
        var quarters = new QuarterReader(db);
        var (quarter, activity) = await MeasureAsync(() => quarters.ActivityAsync(all, window, QueryQuarter.Take, default));
        var (newcomers, _) = await MeasureAsync(() => quarters.NewcomersAsync(all, window, QueryQuarter.Take, default));
        var nearby = new NearbyReader(db);
        var center = await db.PlaceCells.OrderByDescending(c => c.Places).FirstAsync();
        var recruiting = await world.CriteriaAsync(db, new ExploreFilters(Kinds: ["ClinicalStudy"], Study: [StudyFilters.Recruiting]));
        var (near, trials) = await MeasureAsync(() => nearby.TrialsAsync(recruiting, center.Latitude, center.Longitude, 100, 100, default));
        var (named, _) = await MeasureAsync(() => nearby.PlacesAsync(center.Label, SearchStudyPlaces.Limit, default));

        output.WriteLine($"query + facets, no filters (all time, {defaultCounts.Total:N0} rows): {defaultQuery} ms");
        output.WriteLine($"query + facets, since=90d ({recentCounts.Total:N0} rows): {recentQuery} ms");
        output.WriteLine($"{(cursor is null ? "first" : "later")} page, structure + domain + text filters: {filteredPage} ms");
        output.WriteLine($"best matches, same filters: {bestPage} ms");
        output.WriteLine($"places, no filters (all time, {places.Cells.Count:N0} cells): {defaultPlaces} ms");
        output.WriteLine($"places, since=90d: {recentPlaces} ms");
        output.WriteLine($"subjects, no filters (all time): {subjects} ms");
        output.WriteLine($"subjects, since=90d: {recentSubjects} ms");
        output.WriteLine($"funding, no filters (all time, {funding.Awards:N0} awards): {allFunding} ms");
        output.WriteLine($"trials near the busiest place ({trials.Total:N0}): {near} ms, places by name {named} ms");
        output.WriteLine($"quarter, no filters ({activity.Tallies.Where(t => t.Key.Length == 0).Sum(t => t.Count):N0} events): {quarter} ms, newcomers {newcomers} ms");

        defaultCounts.Total.Should().Be(count, "all time is the default window");
        recentCounts.Total.Should().BeGreaterThan(0).And.BeLessThan(count);
        if (count >= 250_000)
        {
            defaultQuery.Should().BeLessThan(800);
            filteredPage.Should().BeLessThan(300);
            defaultPlaces.Should().BeLessThan(800);
        }
    }

    private static async Task<(long Milliseconds, T Result)> MeasureAsync<T>(Func<Task<T>> run)
    {
        var result = await run();
        var times = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            result = await run();
            times.Add(watch.ElapsedMilliseconds);
        }
        return (times.Order().ElementAt(1), result);
    }
}
