using System.Text.Json.Nodes;
using Biostox.Application.Explore.Store;
using Biostox.Application.Follows;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Follows;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Tests.Follows;

/// <summary>
/// Tracked fact changes on PostgreSQL: the writer records them with the batch's stamp, a record's page lists them,
/// and New lists the changed records that match a follow or are watched. Needs <c>BIOSTOX_TEST_POSTGRES</c>.
/// </summary>
public sealed class ChangeFeedTests
{
    [PostgresFact]
    public async Task Changes_AreRecordedWithTheBatchStamp_ShownOnTheRecord_AndListedInNew()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world,
            Study("ctg-nct90000001", "A Heart Study", "RECRUITING", 100),
            Study("ctg-nct90000002", "A Food Allergy Study", "RECRUITING", 40),
            Study("ctg-nct90000003", "A Kidney Study", "RECRUITING", 60));
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        var marker = world.Clock.GetUtcNow();
        world.Clock.Advance(TimeSpan.FromMinutes(1));

        DevelopmentWriteResult written;
        await using (var db = world.Context())
            written = await world.Writer(db).UpsertAsync([
                new(Study("ctg-nct90000001", "A Heart Study", "ACTIVE_NOT_RECRUITING", 120), ExploreWorld.HeartClassification),
                // Results appear on a study whose stored record didn't read them: no change for that fact.
                new(Study("ctg-nct90000002", "A Food Allergy Study", "COMPLETED", 40, hasResults: true), Domains("food")),
                // Another summary only: updated, but nothing tracked changed.
                new(Study("ctg-nct90000003", "A Kidney Study", "RECRUITING", 60) with { Summary = "Now with a longer summary." }, Domains("biopharma")),
                new(Study("ctg-nct90000004", "A New Heart Study", "RECRUITING", 10), ExploreWorld.HeartClassification)
            ]);
        written.Should().Be(new DevelopmentWriteResult(1, 3, 0, 0, 0) { Changes = 3 });

        await using var check = world.Context();
        var changes = await check.DevelopmentChanges.OrderBy(c => c.DevelopmentId).ThenBy(c => c.Field).ToListAsync();
        changes.Select(c => (c.DevelopmentId, c.Field, c.Before, c.After)).Should().Equal(
            ("ctg-nct90000001", "enrollment", "100", "120"),
            ("ctg-nct90000001", "status", "RECRUITING", "ACTIVE_NOT_RECRUITING"),
            ("ctg-nct90000002", "status", "RECRUITING", "COMPLETED"));
        var stamp = await check.Developments.Where(d => d.Id == "ctg-nct90000004").Select(d => d.FirstSeenAt).SingleAsync();
        changes.Should().OnlyContain(c => c.DetectedAt == stamp, "a batch's changes and new developments share one stamp");

        var page = await ExploreWorld.Reader(check).DevelopmentAsync("ctg-nct90000001", default);
        page!.Changes!.Select(c => c.Field).Should().BeEquivalentTo(["status", "enrollment"]);
        (await ExploreWorld.Reader(check).DevelopmentAsync("ctg-nct90000003", default))!.Changes.Should().BeEmpty();

        var heart = new FeedFollow(Guid.NewGuid(), FollowKind.Structure, "heart");
        var watch = new FeedFollow(Guid.NewGuid(), FollowKind.Development, "ctg-nct90000002");
        var kidney = new FeedFollow(Guid.NewGuid(), FollowKind.Development, "ctg-nct90000003");
        var criteria = new FeedCriteria(marker, [heart, watch, kidney]);
        var feed = new FeedReader(check);
        var changed = await feed.ChangesAsync(criteria, 10, default);
        changed.Select(c => c.Card.Id).Should().Equal(["ctg-nct90000001", "ctg-nct90000002"], "same stamp, so by id; the kidney study changed nothing tracked");
        changed[0].FollowIds.Should().Equal(heart.Id);
        changed[0].Changes.Select(c => c.Field).Should().BeEquivalentTo(["status", "enrollment"]);
        changed[1].FollowIds.Should().Equal(watch.Id);
        changed[1].LatestAt.Should().Be(stamp);
        (await feed.ChangedCountAsync(criteria, 100, default)).Should().Be(2);
        (await feed.ChangedCountAsync(criteria, 1, default)).Should().Be(1);
        (await feed.ChangesAsync(criteria, 1, default)).Should().ContainSingle();
        // A watch alone doesn't list the record among new developments; a structure follow lists only the new one.
        (await feed.PageAsync(criteria, null, 10, default)).Items.Select(i => i.Card.Id).Should().Equal("ctg-nct90000004");
        (await feed.ChangesAsync(criteria with { Follows = [watch] }, 10, default)).Select(c => c.Card.Id).Should().Equal("ctg-nct90000002");
        (await feed.ChangesAsync(criteria with { Follows = [kidney] }, 10, default)).Should().BeEmpty();
        (await feed.ChangesAsync(criteria with { After = stamp }, 10, default)).Should().BeEmpty("a marker on the stamp has seen them");

        // The marker covers changes too: it may move up to the newest change, even past every first-seen time.
        await using (var db = world.Context())
            await db.Database.ExecuteSqlRawAsync("""UPDATE "Developments" SET "FirstSeenAt" = "FirstSeenAt" - interval '1 hour'""");
        var seen = await new FollowStore(check).AdvanceSeenAsync(Guid.NewGuid(), Guid.NewGuid(), stamp.AddDays(1), stamp.AddDays(1), default);
        seen.Should().Be(stamp);

        // Writing the same content again records nothing more.
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        await using (var db = world.Context())
            (await world.Writer(db).UpsertAsync([
                new(Study("ctg-nct90000001", "A Heart Study", "ACTIVE_NOT_RECRUITING", 120), ExploreWorld.HeartClassification)
            ])).Changes.Should().Be(0);
        (await check.DevelopmentChanges.CountAsync()).Should().Be(3);
    }

    private static DevelopmentDraft Study(string id, string title, string status, int enrollment, bool? hasResults = null)
    {
        var draft = ExploreWorld.StudyDraft(id, title);
        var facts = new JsonObject { [DevelopmentFacts.Phases] = new JsonArray("PHASE2"), [DevelopmentFacts.Status] = status, [DevelopmentFacts.Enrollment] = enrollment };
        if (hasResults is { } results)
            facts[DevelopmentFacts.HasResults] = results;
        return draft with { Facts = facts };
    }

    private static DevelopmentClassification Domains(params string[] domains) => new(domains, []);

    private static async Task WriteAsync(ExploreWorld world, params DevelopmentDraft[] drafts)
    {
        await using var db = world.Context();
        await world.Writer(db).UpsertAsync(drafts.Select(d => new ClassifiedDraft(d, ExploreWorld.HeartClassification)).ToList());
    }
}
