using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Follows;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Follows;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Biostox.Tests.Follows;
using Jagveer.Platform.Contracts.Problems;

/// <summary>Follows, markers, saved views and New's SQL on PostgreSQL. Needs <c>BIOSTOX_TEST_POSTGRES</c>.</summary>
public sealed class FollowStoreTests
{
    private static readonly Guid Workspace = Guid.NewGuid();
    private static readonly Guid OtherWorkspace = Guid.NewGuid();
    private static readonly Guid TeamWorkspace = Guid.NewGuid();
    private static readonly Guid Alice = Guid.NewGuid();
    private static readonly Guid Bob = Guid.NewGuid();

    [PostgresFact]
    public async Task New_MatchesEveryKindOfFollow_InTheWindow_NewestFirst_WithEachItemsFollows()
    {
        await using var world = await ExploreWorld.CreateAsync();
        var start = world.Clock.GetUtcNow();
        // A sub-millisecond first-seen time: the marker must land exactly on it (PostgreSQL keeps microseconds).
        world.Clock.Advance(TimeSpan.FromTicks(1234));
        await WriteAsync(world, Draft("ctg-nct90000001", "Gene Therapy in Adults With Heart Failure", "AbbVie"), ExploreWorld.HeartClassification);
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        await WriteAsync(world, Draft("ctg-nct90000002", "CRISPR Editing in Sickle Cell Disease", "Moderna"), Domains("biopharma"));
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        // One batch: the same first-seen time, so Id breaks the tie.
        await using (var db = world.Context())
            await world.Writer(db).UpsertAsync([
                new(Draft("ctg-nct90000004", "A Food Allergy Study", "AstraZeneca"), Domains("food")),
                new(Draft("ctg-nct90000003", "A Kidney Study", "AbbVie"), Domains("biopharma"))
            ]);

        var abbvie = SubjectKey.Id(SubjectKind.Organization, "AbbVie");
        var follows = new
        {
            Heart = new FeedFollow(Guid.NewGuid(), FollowKind.Structure, "heart"),
            AbbVie = new FeedFollow(Guid.NewGuid(), FollowKind.Subject, abbvie),
            Azn = new FeedFollow(Guid.NewGuid(), FollowKind.Company, "AZN"),
            Food = new FeedFollow(Guid.NewGuid(), FollowKind.Domain, "food"),
            Crispr = new FeedFollow(Guid.NewGuid(), FollowKind.View, "v1", new ExploreCriteria(null, "CRISPR", [], null, null, null, null)),
            // A view's own time window is ignored: New's window is the marker's.
            HeartByAbbVie = new FeedFollow(Guid.NewGuid(), FollowKind.View, "v2",
                new ExploreCriteria("heart", null, ["biopharma"], null, abbvie, null, DateOnly.MaxValue)),
            Nothing = new FeedFollow(Guid.NewGuid(), FollowKind.Structure, "lungs")
        };
        var all = new[] { follows.Heart, follows.AbbVie, follows.Azn, follows.Food, follows.Crispr, follows.HeartByAbbVie, follows.Nothing };
        var criteria = new FeedCriteria(start, all);

        await using var context = world.Context();
        var feed = new FeedReader(context);
        var counts = await feed.CountsAsync(criteria, default);
        counts.Total.Should().Be(4, "bundled records were first seen weeks before the window");
        counts.ByFollow.Should().BeEquivalentTo(new Dictionary<Guid, int>
        {
            [follows.Heart.Id] = 1, [follows.AbbVie.Id] = 2, [follows.Azn.Id] = 1, [follows.Food.Id] = 1, [follows.Crispr.Id] = 1,
            [follows.HeartByAbbVie.Id] = 1
        });

        var first = await feed.PageAsync(criteria, null, 2, default);
        first.Next.Should().Be(new FeedPosition(first.Items[^1].FirstSeenAt, first.Items[^1].Card.Id));
        first.Items.Select(i => i.Card.Id).Should().Equal("ctg-nct90000003", "ctg-nct90000004");
        first.Items[0].FollowIds.Should().BeEquivalentTo([follows.AbbVie.Id]);
        first.Items[1].FollowIds.Should().BeEquivalentTo([follows.Azn.Id, follows.Food.Id]);
        first.Items[0].Card.Title.Should().Be("A Kidney Study");
        var second = await feed.PageAsync(criteria, new FeedPosition(first.Items[^1].FirstSeenAt, first.Items[^1].Card.Id), 2, default);
        second.Next.Should().BeNull();
        second.Items.Select(i => i.Card.Id).Should().Equal("ctg-nct90000002", "ctg-nct90000001");
        second.Items[1].FollowIds.Should().BeEquivalentTo([follows.Heart.Id, follows.AbbVie.Id, follows.HeartByAbbVie.Id]);
        second.Items[1].FirstSeenAt.Should().Be(new DateTimeOffset(start.UtcTicks + 1230, TimeSpan.Zero), "stored to the microsecond");

        (await feed.CountAsync(criteria, 3, default)).Should().Be(3);
        (await feed.CountAsync(criteria with { After = second.Items[1].FirstSeenAt }, 100, default)).Should().Be(3,
            "a marker on an item's first-seen time excludes exactly that item");
        (await feed.CountAsync(criteria with { Follows = [follows.Nothing] }, 100, default)).Should().Be(0);
        (await feed.CountAsync(criteria with { Follows = [] }, 100, default)).Should().Be(0);
        (await feed.CountsAsync(criteria with { Follows = [follows.Heart] }, default)).Should().BeEquivalentTo(
            new FeedCounts(1, new Dictionary<Guid, int> { [follows.Heart.Id] = 1 }));
        (await feed.CountAsync(criteria with { After = DateTimeOffset.UnixEpoch, Follows = [follows.Azn] }, 1000, default))
            .Should().BeGreaterThan(1, "a marker far back reaches the bundled records too");
        counts.CountedFrom.Should().BeNull("the window holds fewer developments than a read examines");

        // A read examines at most ScanLimit developments of the window, newest first: the counts then cover that part
        // and say where it starts, and paging goes on past it, a page at a time.
        var limited = criteria with { ScanLimit = 3 };
        var partial = await feed.CountsAsync(limited, default);
        partial.Total.Should().Be(3);
        partial.CountedFrom.Should().Be(second.Items[0].FirstSeenAt, "the third newest is the oldest counted");
        partial.ByFollow.Should().BeEquivalentTo(new Dictionary<Guid, int>
        {
            [follows.AbbVie.Id] = 1, [follows.Azn.Id] = 1, [follows.Food.Id] = 1, [follows.Crispr.Id] = 1
        });
        (await feed.CountAsync(limited, 100, default)).Should().Be(3);
        var upTo = await feed.PageAsync(limited, null, 50, default);
        upTo.Items.Select(i => i.Card.Id).Should().Equal("ctg-nct90000003", "ctg-nct90000004", "ctg-nct90000002");
        upTo.Next.Should().Be(new FeedPosition(second.Items[0].FirstSeenAt, "ctg-nct90000002"));
        var rest = await feed.PageAsync(limited, upTo.Next, 50, default);
        rest.Items.Select(i => i.Card.Id).Should().Equal("ctg-nct90000001");
        rest.Next.Should().BeNull();

        var heartOnly = criteria with { Follows = [follows.Heart], ScanLimit = 1 };
        var pages = new List<FeedPage> { await feed.PageAsync(heartOnly, null, 50, default) };
        while (pages[^1].Next is { } next && pages.Count < 10)
            pages.Add(await feed.PageAsync(heartOnly, next, 50, default));
        pages.Should().HaveCount(4, "each page examines one development");
        pages[0].Items.Should().BeEmpty("the newest development matches no follow here, and a page stops at the limit");
        pages.SelectMany(p => p.Items).Select(i => i.Card.Id).Should().Equal("ctg-nct90000001");
        (await feed.CountsAsync(heartOnly, default)).Should().BeEquivalentTo(
            new FeedCounts(0, new Dictionary<Guid, int>(), pages[0].Next!.FirstSeenAt));
    }

    [PostgresFact]
    public async Task Follows_AreIdempotent_Personal_AndLimitedPerList()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var now = world.Clock.GetUtcNow();
        await using (var db = world.Context())
        {
            var store = new FollowStore(db);
            var heart = await AddAsync(store, Follow.Create(Workspace, Alice, FollowKind.Structure, "heart", "Heart", now));
            (await AddAsync(store, Follow.Create(Workspace, Alice, FollowKind.Structure, "heart", "Heart", now))).Id.Should().Be(heart.Id);
            await AddAsync(store, Follow.Create(Workspace, Bob, FollowKind.Structure, "heart", "Heart", now));
            await AddAsync(store, Follow.Create(OtherWorkspace, Alice, FollowKind.Structure, "lungs", "Lungs", now));

            (await store.FollowsAsync(Workspace, Alice, default)).Should().ContainSingle().Which.Id.Should().Be(heart.Id);
            (await store.FollowsAsync(OtherWorkspace, Alice, default)).Should().ContainSingle().Which.TargetId.Should().Be("lungs");
            (await store.RemoveFollowAsync(Workspace, Bob, heart.Id, default)).Should().BeFalse("it is Alice's");
            (await store.RemoveFollowAsync(OtherWorkspace, Alice, heart.Id, default)).Should().BeFalse("it is in another workspace");
            (await store.FollowsAsync(Workspace, Alice, default)).Should().ContainSingle();
        }

        // Concurrent requests for the same target end with one follow, on a person's list as on a team's.
        foreach (var (workspace, owner) in new (Guid, Guid?)[] { (Workspace, Alice), (TeamWorkspace, null) })
        {
            var racers = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
            {
                await using var db = world.Context();
                return await AddAsync(new FollowStore(db), Follow.Create(workspace, owner, FollowKind.Domain, "food", "Food", now));
            }));
            racers.Select(f => f.Id).Distinct().Should().ContainSingle();
        }
        var twice = () => world.Database.ExecuteAsync($"""
            INSERT INTO "Follows" ("Id","WorkspaceId","UserId","TargetKind","TargetId","Label","CreatedAt")
            VALUES (gen_random_uuid(), '{TeamWorkspace}', NULL, 'domain', 'food', 'Food', now())
            """);
        (await twice.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);

        await world.Database.ExecuteAsync(
            $"""
            INSERT INTO "Follows" ("Id","WorkspaceId","UserId","TargetKind","TargetId","Label","CreatedAt")
            SELECT gen_random_uuid(), '{Workspace}', '{Alice}', 'subject', 'organization-' || lpad(to_hex(n), 16, '0'), 'S', now()
            FROM generate_series(1, {Follow.MaxPerList - 3}) n
            """);
        await using (var db = world.Context())
        {
            var store = new FollowStore(db);
            (await store.FollowsAsync(Workspace, Alice, default)).Should().HaveCount(Follow.MaxPerList - 1);
            await AddAsync(store, Follow.Create(Workspace, Alice, FollowKind.Domain, "agriculture", "Agriculture", now));
            var full = () => AddAsync(store, Follow.Create(Workspace, Alice, FollowKind.Domain, "tools", "Tools", now));
            (await full.Should().ThrowAsync<FollowLimitException>()).Which.Code.Should().Be("follow-limit");
            (await AddAsync(store, Follow.Create(Workspace, Alice, FollowKind.Structure, "heart", "Heart", now))).Id
                .Should().NotBeEmpty("an existing follow is still returned at the limit");
            var list = () => store.AddFollowsAsync(Workspace, Bob,
                [.. Enumerable.Range(0, Follow.MaxPerList).Select(n => Follow.Create(Workspace, Bob, FollowKind.Company, $"C{n}", "C", now))], default);
            await list.Should().ThrowAsync<FollowLimitException>();
            (await store.FollowsAsync(Workspace, Bob, default)).Should().ContainSingle("a list past the limit adds nothing");
            await AddAsync(store, Follow.Create(Workspace, Bob, FollowKind.Domain, "tools", "Tools", now));
            await AddAsync(store, Follow.Create(OtherWorkspace, Alice, FollowKind.Domain, "tools", "Tools", now));

            // The team's list has a limit of its own, and everyone sees it beside theirs.
            var shared = await AddAsync(store, Follow.Create(Workspace, null, FollowKind.Domain, "tools", "Tools", now));
            (await store.FollowsAsync(Workspace, Alice, default)).Should().HaveCount(Follow.MaxPerList + 1);
            (await store.FollowsAsync(Workspace, Bob, default)).Should().HaveCount(3).And.Contain(f => f.Id == shared.Id);
            (await store.RemoveFollowAsync(Workspace, Bob, shared.Id, default)).Should().BeFalse("it is the team's");
            (await store.RemoveFollowAsync(Workspace, null, shared.Id, default)).Should().BeTrue();
        }
    }

    [PostgresFact]
    public async Task Markers_OnlyMoveForward_PerPersonAndWorkspace()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var now = world.Clock.GetUtcNow();
        var later = new DateTimeOffset(now.UtcTicks - 5, TimeSpan.Zero);
        await using var db = world.Context();
        var store = new FollowStore(db);
        (await store.SeenUpToAsync(Workspace, Alice, default)).Should().BeNull();
        (await store.AdvanceSeenAsync(Workspace, Alice, now.AddHours(-2), now, default)).Should().Be(now.AddHours(-2));
        (await store.AdvanceSeenAsync(Workspace, Alice, now.AddHours(-3), now, default)).Should().Be(now.AddHours(-2), "it never moves back");
        (await store.AdvanceSeenAsync(Workspace, Alice, later.ToOffset(TimeSpan.FromHours(5)), now, default))
            .Should().Be(new DateTimeOffset(later.UtcTicks / 10 * 10, TimeSpan.Zero));
        (await store.SeenUpToAsync(Workspace, Bob, default)).Should().BeNull();
        (await store.SeenUpToAsync(OtherWorkspace, Alice, default)).Should().BeNull();

        var racers = Enumerable.Range(1, 8).Select(async n =>
        {
            await using var c = world.Context();
            return await new FollowStore(c).AdvanceSeenAsync(OtherWorkspace, Bob, now.AddMinutes(-n), now, default);
        });
        await Task.WhenAll(racers);
        (await store.SeenUpToAsync(OtherWorkspace, Bob, default)).Should().Be(now.AddMinutes(-1));
        (await store.AdvanceSeenAsync(OtherWorkspace, Bob, now.AddDays(1), now, default)).Should().Be(now, "never past now while nothing is stored");
    }

    [PostgresFact]
    public async Task AViewRenamedAfterTheCheck_IsFollowedUnderItsCurrentName()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await using var db = world.Context();
        var store = new FollowStore(db);
        var now = world.Clock.GetUtcNow();
        var view = SavedView.Create(Workspace, Alice, "Heart trials", "{}", now);
        await store.AddViewAsync(view, default);
        var follow = Follow.Create(Workspace, Bob, FollowKind.View, view.Id.ToString(), view.Name, now);
        await using (var renaming = world.Context())
        {
            var tracked = await renaming.SavedViews.SingleAsync();
            tracked.Update("Cardiology", tracked.Query, now.AddMinutes(1));
            await new FollowStore(renaming).UpdateViewAsync(tracked, default);
        }

        (await AddAsync(store, follow)).Label.Should().Be("Cardiology");
        (await store.FollowsAsync(Workspace, Bob, default)).Single().Label.Should().Be("Cardiology");

        // Another request opened before the rename and only edited the filters.
        view.Update(view.Name, """{"lens":"cell"}""", now.AddMinutes(2));
        await store.UpdateViewAsync(view, default);
        view.Name.Should().Be("Cardiology");
        (await store.FollowsAsync(Workspace, Bob, default)).Single().Label.Should().Be("Cardiology");
        await using var deleting = world.Context();
        await new FollowStore(deleting).DeleteViewAsync(view, default);
        view.Update("Already gone", "{}", now.AddMinutes(3));
        await FluentActions.Awaiting(() => store.UpdateViewAsync(view, default)).Should().ThrowAsync<RuleException>();
    }

    /// <summary>
    /// The handler checks the view before the store adds the follow; a delete in between must not leave a follow of a
    /// view that no longer exists (it would count toward the person's 200 for ever).
    /// </summary>
    [PostgresFact]
    public async Task AFollowOfAViewDeletedAfterTheCheck_IsRefused()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var now = world.Clock.GetUtcNow();
        await using var db = world.Context();
        var store = new FollowStore(db);
        var view = SavedView.Create(Workspace, Alice, "Heart trials", "{}", now);
        await store.AddViewAsync(view, default);
        var follow = Follow.Create(Workspace, Bob, FollowKind.View, view.Id.ToString(), view.Name, now);

        await store.DeleteViewAsync(view, default);
        var add = () => AddAsync(store, follow);

        (await add.Should().ThrowAsync<FollowTargetException>()).Which.Code.Should().Be("follow-target");
        (await db.Follows.AsNoTracking().AnyAsync()).Should().BeFalse();
        var other = SavedView.Create(Workspace, Alice, "Lungs", "{}", now);
        await using var fresh = world.Context();
        await new FollowStore(fresh).AddViewAsync(other, default);
        var elsewhere = Follow.Create(OtherWorkspace, Bob, FollowKind.View, other.Id.ToString(), other.Name, now);
        await FluentActions.Awaiting(() => AddAsync(new FollowStore(fresh), elsewhere))
            .Should().ThrowAsync<FollowTargetException>("a view is followed only in its own workspace");
    }

    /// <summary>A delete that starts while a follow of the view is being added waits for it, then removes it too.</summary>
    [PostgresFact]
    public async Task DeletingAView_WhileAFollowOfItIsBeingAdded_LeavesNoFollowBehind()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var now = world.Clock.GetUtcNow();
        var view = SavedView.Create(Workspace, Alice, "Heart trials", "{}", now);
        await using (var db = world.Context())
            await new FollowStore(db).AddViewAsync(view, default);

        // What AddFollowsAsync does inside its transaction: hold the view's row, then write the follow.
        await using var adding = new NpgsqlConnection(world.Database.ConnectionString);
        await adding.OpenAsync();
        await using var transaction = await adding.BeginTransactionAsync();
        await using (var hold = new NpgsqlCommand(
                         """
                         SELECT 1 FROM "SavedViews" WHERE "Id" = @id FOR SHARE;
                         INSERT INTO "Follows" ("Id","WorkspaceId","UserId","TargetKind","TargetId","Label","CreatedAt")
                         VALUES (gen_random_uuid(), @workspace, @user, 'view', @target, 'Heart trials', now())
                         """, adding, transaction))
        {
            hold.Parameters.AddWithValue("id", view.Id);
            hold.Parameters.AddWithValue("workspace", Workspace);
            hold.Parameters.AddWithValue("user", Bob);
            hold.Parameters.AddWithValue("target", view.Id.ToString());
            await hold.ExecuteNonQueryAsync();
        }

        await using var deleting = world.Context();
        var delete = new FollowStore(deleting).DeleteViewAsync(await deleting.SavedViews.SingleAsync(v => v.Id == view.Id), default);
        await Task.Delay(300);
        delete.IsCompleted.Should().BeFalse("deleting the view waits for the follow being added");
        await transaction.CommitAsync();
        await delete;

        await using var check = world.Context();
        (await check.SavedViews.AnyAsync()).Should().BeFalse();
        (await check.Follows.AnyAsync()).Should().BeFalse("the follow committed while the delete waited is removed with the view");
    }

    [PostgresFact]
    public async Task SavedViews_HaveUniqueNamesPerWorkspace_ALimit_AndTakeTheirFollowsWithThem()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var now = world.Clock.GetUtcNow();
        SavedView heart;
        await using (var db = world.Context())
        {
            var store = new FollowStore(db);
            heart = SavedView.Create(Workspace, Alice, "  Heart   trials ", "{}", now);
            heart.Name.Should().Be("Heart trials");
            await store.AddViewAsync(heart, default);
            var duplicate = () => store.AddViewAsync(SavedView.Create(Workspace, Bob, "HEART TRIALS", "{}", now), default);
            (await duplicate.Should().ThrowAsync<ViewNameTakenException>()).Which.Status.Should().Be(409);
            await store.AddViewAsync(SavedView.Create(OtherWorkspace, Alice, "Heart trials", "{}", now), default);
            var lungs = SavedView.Create(Workspace, Bob, "Lungs", "{}", now);
            await store.AddViewAsync(lungs, default);

            await AddAsync(store, Follow.Create(Workspace, Alice, FollowKind.View, heart.Id.ToString(), heart.Name, now));
            await AddAsync(store, Follow.Create(Workspace, Bob, FollowKind.View, heart.Id.ToString(), heart.Name, now));
            await AddAsync(store, Follow.Create(Workspace, Bob, FollowKind.View, lungs.Id.ToString(), lungs.Name, now));

            var tracked = (await store.ViewAsync(Workspace, lungs.Id, default))!;
            tracked.Update("heart trials", "{}", now);
            await FluentActions.Awaiting(() => store.UpdateViewAsync(tracked, default)).Should().ThrowAsync<ViewNameTakenException>();
        }
        await using (var db = world.Context())
        {
            var store = new FollowStore(db);
            (await store.ViewAsync(OtherWorkspace, heart.Id, default)).Should().BeNull("a view is found only through its workspace");
            var tracked = (await store.ViewAsync(Workspace, heart.Id, default))!;
            tracked.Update("Cardiology", "{\"lens\":\"body\"}", now);
            await store.UpdateViewAsync(tracked, default);
            (await store.FollowsAsync(Workspace, Bob, default)).Should().Contain(f => f.TargetId == heart.Id.ToString() && f.Label == "Cardiology");

            await store.DeleteViewAsync(tracked, default);
            (await store.ViewsAsync(Workspace, default)).Select(v => v.Name).Should().Equal("Lungs");
            (await store.FollowsAsync(Workspace, Alice, default)).Should().BeEmpty();
            (await store.FollowsAsync(Workspace, Bob, default)).Should().ContainSingle().Which.Label.Should().Be("Lungs");
            (await store.ViewsAsync(OtherWorkspace, default)).Should().ContainSingle();
        }

        await world.Database.ExecuteAsync(
            $$"""
            INSERT INTO "SavedViews" ("Id","WorkspaceId","Name","NormalizedName","Query","CreatedBy","CreatedAt","UpdatedAt")
            SELECT gen_random_uuid(), '{{Workspace}}', 'View ' || n, 'view ' || n, '{}', '{{Alice}}', now(), now()
            FROM generate_series(1, {{SavedView.MaxPerWorkspace - 1}}) n
            """);
        await using (var db = world.Context())
        {
            var store = new FollowStore(db);
            var full = () => store.AddViewAsync(SavedView.Create(Workspace, Alice, "One too many", "{}", now), default);
            (await full.Should().ThrowAsync<ViewLimitException>()).Which.Code.Should().Be("view-limit");
            await store.AddViewAsync(SavedView.Create(OtherWorkspace, Alice, "Another workspace", "{}", now), default);
        }
    }

    /// <summary>
    /// The marker race: a batch written while a reader marks New seen must still show once it
    /// commits. First-seen times are taken under the write lock (held to commit), and the marker never passes the newest
    /// committed one, whatever time the reader sends.
    /// </summary>
    [PostgresFact]
    public async Task New_ShowsABatchThatCommitsAfterTheMarkerMoved()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var start = world.Clock.GetUtcNow();
        await WriteAsync(world, Draft("ctg-nct90000001", "Gene Therapy in Adults With Heart Failure", "AbbVie"), ExploreWorld.HeartClassification);
        world.Clock.Advance(TimeSpan.FromMinutes(1));

        var marker = DateTimeOffset.MinValue;
        await using (var writing = world.Context())
        {
            await writing.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await writing.Database.BeginTransactionAsync();
                await world.Writer(writing).UpsertAsync([new(Draft("ctg-nct90000002", "A Heart Study", "AbbVie"), ExploreWorld.HeartClassification)]);
                // A reader marks New seen as far as it may while the batch is written.
                await using (var reading = world.Context())
                    marker = await new FollowStore(reading).AdvanceSeenAsync(Workspace, Alice, start.AddDays(1), start.AddDays(1), default);
                await transaction.CommitAsync();
            });
        }

        await using var db = world.Context();
        var firstSeen = await db.Developments.Where(d => d.Id != "ctg-nct90000001").Select(d => d.FirstSeenAt).SingleAsync();
        marker.Should().BeBefore(firstSeen);
        var page = await new FeedReader(db).PageAsync(new FeedCriteria(marker, [new FeedFollow(Guid.NewGuid(), FollowKind.Structure, "heart")]),
            null, 10, default);
        page.Items.Select(i => i.Card.Id).Should().Equal("ctg-nct90000002");
    }

    /// <summary>A worker whose clock is behind still stamps its batch after everything already stored, so New's order is commit order.</summary>
    [PostgresFact]
    public async Task FirstSeenTimes_FollowCommitOrder_AcrossWorkerClocks()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world, Draft("ctg-nct90000001", "A Heart Study", "AbbVie"), ExploreWorld.HeartClassification);
        var behind = new TestClock(world.Clock.GetUtcNow().AddHours(-1));
        await using (var db = world.Context())
            await new DevelopmentWriter(db, new IssuerDirectory(db), behind).UpsertAsync([
                new(Draft("ctg-nct90000002", "Another Heart Study", "AbbVie"), ExploreWorld.HeartClassification)]);
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        await WriteAsync(world, Draft("ctg-nct90000003", "A Third Heart Study", "AbbVie"), ExploreWorld.HeartClassification);

        await using var check = world.Context();
        var stamps = await check.Developments.OrderBy(d => d.Id).Select(d => d.FirstSeenAt).ToListAsync();
        stamps.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        stamps[1].Should().Be(stamps[0].AddTicks(10), "one microsecond after the newest stored");
        stamps[2].Should().Be(world.Clock.GetUtcNow(), "a clock ahead of everything stored is used as it is");
    }

    private static async Task<Follow> AddAsync(FollowStore store, Follow follow) =>
        (await store.AddFollowsAsync(follow.WorkspaceId, follow.UserId, [follow], default)).Single();

    private static DevelopmentDraft Draft(string id, string title, string sponsor) =>
        ExploreWorld.StudyDraft(id, title, sponsor) with { Subjects = [new DraftSubject(SubjectKind.Organization, sponsor, "Lead sponsor")] };

    private static DevelopmentClassification Domains(params string[] domains) => new(domains, []);

    private static async Task WriteAsync(ExploreWorld world, DevelopmentDraft draft, DevelopmentClassification classification)
    {
        await using var db = world.Context();
        await world.Writer(db).UpsertAsync([new ClassifiedDraft(draft, classification)]);
    }
}
