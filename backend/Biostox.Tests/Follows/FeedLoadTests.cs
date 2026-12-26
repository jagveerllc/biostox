using System.Diagnostics;
using Biostox.Application.Explore;
using Biostox.Application.Follows;
using Biostox.Application.Markets;
using Biostox.Domain.Follows;
using Biostox.Infrastructure.Follows;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Biostox.Tests.Follows;

/// <summary>
/// New on a generated store (<see cref="ExploreDataGenerator"/>: first-seen times spread over about two years) with
/// 1,000 follows. The suite runs it small; <c>BIOSTOX_EXPLORE_LOAD=250000</c> measures at full size and asserts that,
/// however old the marker (7 days to all time; New looks back at most a year, the reader alone further), the badge
/// count answers under 300 ms and New's first page with its per-follow counts under 800 ms, because each read
/// examines at most <see cref="NewFeed.ScanLimit"/> developments. Two sets of follows: broad (every structure,
/// domain and company, the commonest subjects and ten views, so nearly everything matches) and narrow (rare subjects
/// and views searching for phrases, so little does and the badge can't stop early). Each figure is the median of
/// three runs after one warm-up. Readouts (active studies due within 90 or 366 days, over everything or either set
/// of follows) answer under 500 ms.
/// </summary>
public sealed class FeedLoadTests(ITestOutputHelper output)
{
    private const string LoadVariable = "BIOSTOX_EXPLORE_LOAD";

    [PostgresFact]
    public async Task GeneratedStore_AnswersNewQuickly_With1000Follows()
    {
        var count = int.TryParse(Environment.GetEnvironmentVariable(LoadVariable), out var n) ? n : 3000;
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var now = world.Clock.GetUtcNow();
        await ExploreDataGenerator.GenerateAsync(world.Database.ConnectionString, count, now);

        await using var db = world.Context();
        // Generated subject labels end with their index; lower indexes are named by more developments.
        var subjects = await db.Database.SqlQueryRaw<string>(
            """SELECT "Id" AS "Value" FROM "Subjects" ORDER BY (regexp_replace("Label", '^.* ', ''))::int""").ToListAsync();
        var views = new[]
        {
            new ExploreCriteria(null, "CRISPR", [], null, null, null, null),
            new ExploreCriteria(null, "antibody lymphoma", [], null, null, null, null),
            new ExploreCriteria("heart", null, ["biopharma"], null, null, null, null),
            new ExploreCriteria("lungs", "vaccine", [], null, null, null, null),
            new ExploreCriteria(null, null, ["food", "agriculture"], null, null, null, null),
            new ExploreCriteria(null, "sequencing", [], ExploreDataGenerator.SymbolPrefix + "03", null, null, null),
            new ExploreCriteria(null, null, [], null, subjects[0], null, null),
            new ExploreCriteria("lab-sequencing", null, [], null, null, null, null),
            new ExploreCriteria(null, "\"gene therapy\" -mouse", ["biopharma"], null, null, null, null),
            new ExploreCriteria(null, "diabetes OR obesity", [], null, null, null, null)
        };
        var viewFollows = views.Select(v => new FeedFollow(Guid.NewGuid(), FollowKind.View, Guid.NewGuid().ToString(), v)).ToList();

        var broad = ExploreTaxonomy.Structures.Select(s => Feed(FollowKind.Structure, s.Id))
            .Concat(ExploreTaxonomy.Domains.Select(d => Feed(FollowKind.Domain, d.Id)))
            .Concat(Enumerable.Range(0, 28).Select(i => Feed(FollowKind.Company, $"{ExploreDataGenerator.SymbolPrefix}{i:00}")))
            .ToList();
        broad.AddRange(subjects.Take(Follow.MaxPerList - broad.Count - viewFollows.Count).Select(s => Feed(FollowKind.Subject, s)));
        broad.AddRange(viewFollows);
        var phrases = new[]
        {
            "CRISPR antibody lymphoma", "heart lung kidney", "liver brain mitochondria", "vaccine gene therapy", "cell protein enzyme",
            "soil microbiome fermentation", "sequencing imaging diabetes", "obesity Alzheimer oncology", "RNA peptide bioreactor",
            "crop climate marine"
        };
        var rare = Follow.MaxPerList - phrases.Length;
        var narrow = subjects.Skip(Math.Min(5000, subjects.Count - rare)).Take(rare).Select(s => Feed(FollowKind.Subject, s))
            .Concat(phrases.Select(p => new FeedFollow(Guid.NewGuid(), FollowKind.View, Guid.NewGuid().ToString(),
                new ExploreCriteria(null, $"\"{p}\"", [], null, null, null, null))))
            .ToList();
        broad.Should().HaveCount(Follow.MaxPerList);
        narrow.Should().HaveCount(Follow.MaxPerList);

        var feed = new FeedReader(db);
        output.WriteLine($"{count:N0} developments, {Follow.MaxPerList} follows");
        var bars = new List<(string Name, long Ms, long Bar)>();
        foreach (var (name, follows) in new[] { ("broad", broad), ("narrow", narrow) })
        foreach (var (window, after) in new[]
                 {
                     ("7 days", now.AddDays(-7)), ("30 days", now.AddDays(-30)), ("1 year", now.AddYears(-1)),
                     ("all", DateTimeOffset.UnixEpoch)
                 })
        {
            var criteria = new FeedCriteria(after, follows);
            var (badgeMs, badge) = await MeasureAsync(() => feed.CountAsync(criteria, GetNewCount.Cap, default));
            var (firstMs, first) = await MeasureAsync(async () =>
            {
                var page = await feed.PageAsync(criteria, null, GetNew.DefaultLimit, default);
                var counts = await feed.CountsAsync(criteria, default);
                return (page, counts);
            });
            var (laterMs, _) = await MeasureAsync(() => feed.PageAsync(criteria, first.page.Next, GetNew.DefaultLimit, default));
            var counted = first.counts.CountedFrom is { } from ? $" since {(now - from).TotalDays:0.0} days back" : "";
            output.WriteLine($"{name,-6} {window,-7}: badge {badge,3} in {badgeMs,4} ms; first page + counts ({first.counts.Total:N0} matching{counted}, " +
                             $"{first.counts.ByFollow.Count} follows with news) {firstMs,5} ms; later page {laterMs,4} ms");

            first.counts.Total.Should().BeGreaterThanOrEqualTo(first.page.Items.Count);
            badge.Should().Be(Math.Min(first.counts.Total, GetNewCount.Cap));
            first.page.Items.Should().OnlyContain(i => i.FollowIds.Count > 0 && i.FirstSeenAt > after);
            bars.Add(($"{name} {window} badge", badgeMs, 300));
            bars.Add(($"{name} {window} first page", firstMs, 800));
            if (count >= 250_000)
                (first.counts.CountedFrom is null).Should().Be(window is "7 days" or "30 days", "a month of this store is under the scan limit and a year is over it");
        }

        // Readouts: active studies due within the window, soonest first, over everything or the follows.
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        foreach (var (name, follows) in new[] { ("all", (List<FeedFollow>?)null), ("broad", broad), ("narrow", narrow) })
        foreach (var days in new[] { 90, GetReadouts.MaxDays })
        {
            var query = new ReadoutQuery(ReadoutList.Upcoming, today, today.AddDays(days), ExploreCriteria.All, follows);
            var (ms, page) = await MeasureAsync(() => feed.ReadoutsAsync(query, default));
            output.WriteLine($"readouts {name,-6} {days,3} days: {page.Total,3} due in {ms,4} ms");
            page.Rows.Select(r => r.Record.Id).Should().OnlyHaveUniqueItems();
            if (count >= 250_000 && name != "narrow")
                page.Total.Should().BeGreaterThan(page.Rows.Count, "the generated store has plenty of studies due");
            bars.Add(($"readouts {name} {days} days", ms, 500));
        }
        if (count >= 250_000)
            bars.Should().OnlyContain(b => b.Ms < b.Bar, "New and Readouts answer within the bar");
    }

    private static FeedFollow Feed(string kind, string target) => new(Guid.NewGuid(), kind, target);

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
