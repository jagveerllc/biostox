using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Follows;
using Biostox.Infrastructure.Database;
using Biostox.Infrastructure.Intelligence;
using Biostox.Infrastructure.Workspaces;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Follows;

/// <summary>Briefings (docs/workspaces.md "Briefings"): when they are due, who may do what, and what is posted.</summary>
public sealed class BriefingTests
{
    private const string Weekdays = BriefingEvents.Weekdays;
    private const string Mondays = BriefingEvents.Mondays;

    [Theory] // 21 December 2026 is a Monday.
    [InlineData("2026-12-22T10:05", new[] { Weekdays }, "2026-12-21T10:00", false)]
    [InlineData("2026-12-22T23:59", new[] { Weekdays, Mondays }, "2026-12-21T10:00", false)]
    [InlineData("2026-12-22T10:04", new[] { Weekdays }, null, false)] // What was being saved at ten is still on its way.
    [InlineData("2026-12-22T12:00", new[] { Mondays }, null, false)]
    [InlineData("2026-12-22T12:00", new string[0], null, false)]
    [InlineData("2026-12-21T12:00", new[] { Weekdays }, "2026-12-18T10:00", false)]
    [InlineData("2026-12-21T12:00", new[] { Mondays }, "2026-12-14T10:00", true)]
    [InlineData("2026-12-21T12:00", new[] { Weekdays, Mondays }, "2026-12-14T10:00", true)]
    [InlineData("2026-12-20T12:00", new[] { Weekdays, Mondays }, null, false)]
    public void ABriefing_CoversTheTimeSinceTheOneBefore(string now, string[] events, string? from, bool weekly)
    {
        var due = BriefingSchedule.Due(At(now), events);

        due.Should().Be(from is null ? null : new BriefingRound(At(from), At(now[..10] + "T10:00"), weekly));
    }

    [Theory]
    [InlineData("2026-12-22T09:00", new[] { Weekdays }, "2026-12-22T10:00")]
    [InlineData("2026-12-22T10:04", new[] { Weekdays }, "2026-12-22T10:00")]
    [InlineData("2026-12-22T10:05", new[] { Weekdays }, "2026-12-23T10:00")]
    [InlineData("2026-12-25T11:00", new[] { Weekdays }, "2026-12-28T10:00")]
    [InlineData("2026-12-21T11:00", new[] { Mondays }, "2026-12-28T10:00")]
    [InlineData("2026-12-21T11:00", new string[0], null)]
    public void TheNextBriefing_IsOnTheNextOfItsDays(string now, string[] events, string? next) =>
        BriefingSchedule.Next(At(now), events).Should().Be(next is null ? null : At(next));

    [PostgresFact]
    public async Task ATeamsBriefing_ListsWhatItsListMatches_UnderAMembersComment()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var ada = await factory.SignInAsync("Ada", ClaimWorkspace.Team("owner"));
        var bob = await factory.SignInAsync("Bob", ClaimWorkspace.Team("member"));
        var vera = await factory.SignInAsync("Vera", ClaimWorkspace.Team("viewer"));

        // Where it goes is for Owners and Admins. What it says is for everybody who edits.
        (await bob.GetAsync("/api/workspaces/acme/channel")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bob.PutAsJsonAsync("/api/workspaces/acme/channel", Channel(Weekdays))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ada.GetAsync("/api/workspaces/acme/channel")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SayAsync(bob, "Too early")).StatusCode.Should().Be(HttpStatusCode.Conflict, "no briefing is posted yet");
        (await ada.PutAsJsonAsync("/api/workspaces/acme/channel", Channel("briefing.hourly"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ada.PutAsJsonAsync("/api/workspaces/acme/channel", Channel(Weekdays, Mondays))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SayAsync(vera, "Hello")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SayAsync(bob, new string('x', 501))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await SayAsync(bob, "  The first one\u0000 is ours.\u0007 ")).StatusCode.Should().Be(HttpStatusCode.OK);
        var waiting = await vera.GetFromJsonAsync<JsonElement>("/api/workspaces/acme/briefing");
        waiting.GetProperty("nextAt").GetDateTimeOffset().Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(-5));
        waiting.GetProperty("comment").ToString().Should().Be("""{"text":"The first one is ours.","by":"Bob"}""");

        // The team follows the heart. What Bob follows himself is his own.
        await FollowAsync(ada, "structure", "heart", team: true);
        await FollowAsync(bob, "domain", "biopharma", team: false);
        var tuesday = DateTimeOffset.UtcNow.Date.AddDays(1);
        while (tuesday.DayOfWeek != DayOfWeek.Tuesday)
            tuesday = tuesday.AddDays(1);
        var clock = new TestClock(new DateTimeOffset(tuesday.AddHours(10).AddMinutes(6), TimeSpan.Zero));
        await StudyAsync(database, "ctg-nct99000001", clock.GetUtcNow().AddHours(-2), due: tuesday.AddDays(10), heart: true);
        await StudyAsync(database, "ctg-nct99000002", clock.GetUtcNow().AddHours(-2), due: tuesday.AddDays(10), heart: false);

        await RunAsync(factory, clock);
        await RunAsync(factory, clock);

        // Simulate a worker that selected the same round before the first saved it, then arrived late.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var briefing = await scope.ServiceProvider.GetRequiredService<WorkspacesDbContext>().Briefings.SingleAsync();
            var late = ActivatorUtilities.CreateInstance<BriefingWorker>(factory.Services, clock);
            await late.PostAsync(briefing.WorkspaceId, BriefingSchedule.Due(clock.GetUtcNow(), BriefingEvents.All)!, default);
        }
        (await PostsAsync(database)).Should().Be(1, "a day has one");
        var post = await LastAsync(database);
        post.GetProperty("event").GetString().Should().Be(Weekdays);
        post.GetProperty("text").GetString().Should().Be("Since Monday: 1 new record");
        post.GetProperty("place").GetString().Should().Be("Acme · Biostox");
        post.GetProperty("url").GetString().Should().Be($"{TestAccounts.PublicUrl}/w/acme/new");
        post.GetProperty("detail").GetString().Should().Be("Bob: The first one is ours.");
        var item = post.GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        item.GetProperty("text").GetString().Should().Be("Study ctg-nct99000001");
        item.GetProperty("url").GetString().Should().Be($"{TestAccounts.PublicUrl}/w/acme/d/ctg-nct99000001");
        (await vera.GetFromJsonAsync<JsonElement>("/api/workspaces/acme/briefing")).GetProperty("comment").ValueKind
            .Should().Be(JsonValueKind.Null, "it was said");

        // Nothing is new the day after, so nothing is posted, and what Bob says waits.
        (await SayAsync(bob, "Still here")).EnsureSuccessStatusCode();
        clock.Advance(TimeSpan.FromDays(1));
        await RunAsync(factory, clock);
        (await PostsAsync(database)).Should().Be(1);

        // Monday's looks back a week and ahead two.
        clock.Advance(TimeSpan.FromDays(5));
        await RunAsync(factory, clock);
        post = await LastAsync(database);
        post.GetProperty("event").GetString().Should().Be(Mondays);
        post.GetProperty("text").GetString().Should().Be("Last week: 1 new record. Due in the next two weeks: 1");
        post.GetProperty("detail").GetString().Should().Be("Bob: Still here");
        post.GetProperty("items")[1].GetProperty("detail").GetString().Should().StartWith("Due ").And.EndWith("Phase 3");

        // Accounts says that the team has no Biostox any more.
        foreach (var name in new[] { "Ada", "Bob", "Vera" })
            factory.Accounts.Token(name, ClaimWorkspace.Claim(ClaimWorkspace.Team(name == "Ada" ? "owner" : "member") with { Product = "another", Revision = 2 }));
        factory.ForgetAnswers();
        clock.Advance(TimeSpan.FromDays(1));
        await StudyAsync(database, "ctg-nct99000003", clock.GetUtcNow().AddHours(-2), due: tuesday.AddDays(100), heart: true);
        await RunAsync(factory, clock);
        (await PostsAsync(database)).Should().Be(2);
    }

    [PostgresFact]
    public async Task APersonalWorkspacesBriefing_IsAboutWhatItsPersonFollows_FromTheDayAfterItWasSetUp()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var ada = await factory.SignInAsync("Ada");
        (await ada.PutAsJsonAsync("/api/workspaces/ada/channel", Channel(Weekdays))).EnsureSuccessStatusCode();
        (await ada.PostAsJsonAsync("/api/workspaces/ada/follows", new { kind = "structure", targetId = "heart" })).EnsureSuccessStatusCode();
        // The next weekday's round starts after the channel was set up, and the last one was before.
        var next = BriefingSchedule.Next(DateTimeOffset.UtcNow, [Weekdays])!.Value;
        var clock = new TestClock(next.AddMinutes(6));
        await StudyAsync(database, "ctg-nct99000001", next.AddMinutes(-1), due: next.UtcDateTime.AddDays(100), heart: true);
        await database.ExecuteAsync($"""UPDATE "Channels" SET "ChangedAt" = '{next.AddMinutes(1):O}'""");
        await RunAsync(factory, clock);
        (await PostsAsync(database)).Should().Be(0, "it was set up after the hour");

        await database.ExecuteAsync($"""UPDATE "Channels" SET "ChangedAt" = '{next.AddMinutes(-1):O}'""");
        await RunAsync(factory, clock);
        (await PostsAsync(database)).Should().Be(1);
        (await LastAsync(database)).TryGetProperty("detail", out _).Should().BeFalse("nobody said anything");
    }

    private static DateTimeOffset At(string time) => DateTimeOffset.Parse(time + ":00Z", System.Globalization.CultureInfo.InvariantCulture);

    private static object Channel(params string[] events) => new { format = "signed", address = "https://hooks.example.com/abcd1234", events, enabled = true };

    private static Task<HttpResponseMessage> SayAsync(HttpClient client, string text) =>
        client.PutAsJsonAsync("/api/workspaces/acme/briefing/comment", new { text });

    private static async Task FollowAsync(HttpClient client, string kind, string targetId, bool team) =>
        (await client.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind, targetId, team })).EnsureSuccessStatusCode();

    private static Task RunAsync(BiostoxApiFactory factory, TimeProvider clock) =>
        ActivatorUtilities.CreateInstance<BriefingWorker>(factory.Services, clock).RunAsync(default);

    private static Task<long> PostsAsync(TemporaryDatabase database) => database.ScalarAsync("""SELECT count(*) FROM "ChannelPosts" """);

    private static async Task<JsonElement> LastAsync(TemporaryDatabase database) =>
        JsonSerializer.Deserialize<JsonElement>((await database.TextAsync("""SELECT "Message" FROM "ChannelPosts" ORDER BY "CreatedAt" DESC LIMIT 1"""))!);

    private static async Task StudyAsync(TemporaryDatabase database, string id, DateTimeOffset seenAt, DateTime due, bool heart)
    {
        var options = new DbContextOptionsBuilder<IntelligenceDbContext>();
        options.UseNpgsql(database.ConnectionString, BiostoxDatabase.Postgres<IntelligenceDbContext>);
        await using var db = new IntelligenceDbContext(options.Options);
        var draft = ExploreWorld.StudyDraft(id, $"Study {id}") with
        {
            Facts = new JsonObject
            {
                ["phases"] = new JsonArray("PHASE3"), ["status"] = "RECRUITING", ["primaryCompletionDateType"] = "ESTIMATED",
                ["primaryCompletionDate"] = due.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            }
        };
        await new DevelopmentWriter(db, new IssuerDirectory(db), new TestClock(seenAt))
            .UpsertAsync([new(draft, heart ? ExploreWorld.HeartClassification : Application.Explore.Store.DevelopmentClassification.None)]);
    }
}
