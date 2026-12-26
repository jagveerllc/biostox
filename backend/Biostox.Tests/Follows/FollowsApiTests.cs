using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Application.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Follows;

/// <summary>
/// Follows, New and saved views over HTTP on a migrated, seeded database, with signed-in people:
/// personal rows never cross people or workspaces, saved views follow the roles table, and anything that isn't the
/// caller's answers 404.
/// </summary>
public sealed class FollowsApiTests
{
    private static readonly string AbbVie = SubjectKey.Id(SubjectKind.Organization, "AbbVie");

    [PostgresFact]
    public async Task Follows_ArePersonal_PerWorkspace_AndCheckTheirTargets()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var (alice, bob, carol, _) = await TeamAsync(factory);
        var personal = await PersonalAsync(alice);

        var heart = await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "structure", targetId = "heart" }));
        heart.GetProperty("label").GetString().Should().Be("Heart");
        heart.GetProperty("kind").GetString().Should().Be("structure");
        var again = await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "structure", targetId = "heart" }));
        again.GetProperty("id").GetString().Should().Be(heart.GetProperty("id").GetString(), "following twice returns the same follow");
        (await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "company", targetId = "AZN" })))
            .GetProperty("label").GetString().Should().StartWith("AZN · AstraZeneca");
        (await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "subject", targetId = AbbVie })))
            .GetProperty("label").GetString().Should().Be("AbbVie");
        (await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "domain", targetId = "food" })))
            .GetProperty("label").GetString().Should().Be("Food and cellular agriculture");
        var lungs = await OkAsync(await alice.PostAsJsonAsync($"/api/workspaces/{personal}/follows", new { kind = "structure", targetId = "lungs" }));

        foreach (var (kind, target) in new[]
                 {
                     ("structure", "imaginary"), ("domain", "astrology"), ("subject", "organization-0000000000000000"),
                     ("subject", "AbbVie"), ("company", "ZZZZ"), ("view", Guid.NewGuid().ToString()), ("view", "not-a-view")
                 })
        {
            var refused = await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind, targetId = target });
            refused.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"{kind} {target}");
            (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString().Should().Be("follow-target");
        }
        (await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "planet", targetId = "mars" })).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        (await alice.PostAsync("/api/workspaces/acme/follows", Json("{\"kind\":\"structure\",\"targetId\":\"heart\",\"userId\":\"x\"}")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Each list is the caller's own, in that workspace only.
        (await ListAsync(alice, "/api/workspaces/acme/follows")).Select(f => f.GetProperty("targetId").GetString())
            .Should().BeEquivalentTo(["heart", "AZN", AbbVie, "food"]);
        (await ListAsync(alice, $"/api/workspaces/{personal}/follows")).Should().ContainSingle()
            .Which.GetProperty("targetId").GetString().Should().Be("lungs");
        (await ListAsync(bob, "/api/workspaces/acme/follows")).Should().BeEmpty();
        // A Viewer can follow: it's personal.
        await OkAsync(await carol.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "structure", targetId = "heart" }));
        (await ListAsync(carol, "/api/workspaces/acme/follows")).Should().ContainSingle();

        // Someone else's follow, or one from another workspace, isn't there to delete.
        var heartId = heart.GetProperty("id").GetString();
        (await bob.DeleteAsync($"/api/workspaces/acme/follows/{heartId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.DeleteAsync($"/api/workspaces/{personal}/follows/{heartId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.DeleteAsync($"/api/workspaces/acme/follows/{lungs.GetProperty("id").GetString()}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.DeleteAsync("/api/workspaces/acme/follows/not-a-guid")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bob.DeleteAsync($"/api/workspaces/{personal}/follows/{lungs.GetProperty("id").GetString()}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
        var removed = await OkAsync(await alice.DeleteAsync($"/api/workspaces/acme/follows/{heartId}"));
        removed.GetProperty("id").GetString().Should().Be(heartId);
        (await alice.DeleteAsync($"/api/workspaces/acme/follows/{heartId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ListAsync(carol, "/api/workspaces/acme/follows")).Should().ContainSingle("Alice unfollowing leaves Carol's follow");

        // Markers are personal too.
        await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/new/seen", new { upTo = "2026-11-01T00:00:00Z" }));
        (await OkAsync(await alice.GetAsync("/api/workspaces/acme/new/count"))).GetProperty("seenUpTo").GetDateTimeOffset()
            .Should().Be(DateTimeOffset.Parse("2026-11-01T00:00:00Z"));
        (await OkAsync(await bob.GetAsync("/api/workspaces/acme/new/count"))).GetProperty("seenUpTo").ValueKind.Should().Be(JsonValueKind.Null);
        (await OkAsync(await alice.GetAsync($"/api/workspaces/{personal}/new"))).GetProperty("seenUpTo").ValueKind.Should().Be(JsonValueKind.Null);

        // Outside the workspace, nothing exists.
        var outsider = factory.SignedIn("Eve");
        foreach (var response in new[]
                 {
                     await outsider.GetAsync("/api/workspaces/acme/follows"),
                     await outsider.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "structure", targetId = "heart" }),
                     await outsider.DeleteAsync($"/api/workspaces/acme/follows/{heartId}"),
                     await outsider.GetAsync("/api/workspaces/acme/new"),
                     await outsider.GetAsync("/api/workspaces/acme/new/count"),
                     await outsider.PostAsJsonAsync("/api/workspaces/acme/new/seen", new { upTo = DateTimeOffset.UtcNow }),
                     await outsider.GetAsync("/api/workspaces/acme/views"),
                     await outsider.PostAsJsonAsync("/api/workspaces/acme/views", new { name = "Mine" }),
                     await bob.GetAsync($"/api/workspaces/{personal}/follows"),
                     await bob.GetAsync($"/api/workspaces/{personal}/new")
                 })
            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task ATeamsList_ReachesEveryMember_AndMembersAndAboveChangeIt()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var (alice, bob, carol, _) = await TeamAsync(factory);
        const string follows = "/api/workspaces/acme/follows";
        await database.ExecuteAsync(AlertFeedsApiTests.Arrive);

        var food = await OkAsync(await bob.PostAsJsonAsync(follows, new { kind = "domain", targetId = "biopharma", team = true }));
        food.GetProperty("team").GetBoolean().Should().BeTrue();
        (await OkAsync(await alice.PostAsJsonAsync(follows + "/list", new { names = new[] { "AZN", "Biopharma" }, team = true })))
            .GetProperty("followed").EnumerateArray().Select(f => (Text(f, "targetId"), f.GetProperty("team").GetBoolean()))
            .Should().Equal(("AZN", true), ("biopharma", true));

        // Everyone has it, a Viewer too, and New matches it for them.
        (await ListAsync(carol, follows)).Select(f => Text(f, "targetId")).Should().BeEquivalentTo("biopharma", "AZN");
        var foodId = Text(food, "id");
        var news = await OkAsync(await carol.GetAsync("/api/workspaces/acme/new"));
        news.GetProperty("total").GetInt32().Should().BePositive();
        news.GetProperty("items").EnumerateArray().Should().OnlyContain(i => i.GetProperty("followIds").EnumerateArray().Any(id => id.GetString() == foodId));
        (await OkAsync(await carol.GetAsync("/api/workspaces/acme/new/count"))).GetProperty("count").GetInt32().Should().BePositive();

        // What a person follows too is matched once, as their own.
        var own = await OkAsync(await carol.PostAsJsonAsync(follows, new { kind = "domain", targetId = "biopharma" }));
        own.GetProperty("team").GetBoolean().Should().BeFalse();
        (await ListAsync(carol, follows)).Should().HaveCount(3);
        (await OkAsync(await carol.GetAsync("/api/workspaces/acme/new"))).GetProperty("groups").EnumerateArray()
            .Select(g => Text(g, "followId")).Should().Contain(Text(own, "id")).And.NotContain(foodId);

        foreach (var refused in new[]
                 {
                     await carol.PostAsJsonAsync(follows, new { kind = "structure", targetId = "heart", team = true }),
                     await carol.PostAsJsonAsync(follows + "/list", new { names = new[] { "heart" }, team = true }),
                     await carol.DeleteAsync($"{follows}/{foodId}")
                 })
            refused.StatusCode.Should().Be(HttpStatusCode.Forbidden, "a Viewer reads the team's list");
        (await alice.PostAsJsonAsync($"/api/workspaces/{await PersonalAsync(alice)}/follows", new { kind = "structure", targetId = "heart", team = true }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a Personal workspace has no team");

        await OkAsync(await alice.DeleteAsync($"{follows}/{foodId}"));
        (await ListAsync(bob, follows)).Should().ContainSingle().Which.GetProperty("targetId").GetString().Should().Be("AZN");
        (await ListAsync(carol, follows)).Should().HaveCount(2, "Carol's own follow stays");
    }

    [PostgresFact]
    public async Task AListOfNames_FollowsWhatItMatches_AndSuggestsTheClosestForTheRest()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var (alice, _, _, _) = await TeamAsync(factory);
        const string list = "/api/workspaces/acme/follows/list";
        await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "company", targetId = "AZN" }));

        var result = await OkAsync(await alice.PostAsJsonAsync(list, new
        {
            names = new[]
            {
                "nct07911553", "NCT00000000", "AZN", "astrazeneca plc", " daratumumab ", "Daratumumab", "HEART",
                "Food and cellular agriculture", "Yale University", "daratumumb", "Regeneron Pharma", "zzyzx"
            }
        }));

        result.GetProperty("followed").EnumerateArray().Select(f => (Text(f, "kind"), Text(f, "targetId"))).Should().Equal(
            ("development", "ctg-nct07911553"), ("company", "AZN"),
            ("subject", SubjectKey.Id(SubjectKind.Intervention, "Daratumumab")), ("structure", "heart"), ("domain", "food"),
            ("subject", SubjectKey.Id(SubjectKind.Organization, "Yale University")));
        var unmatched = result.GetProperty("unmatched").EnumerateArray().ToDictionary(u => Text(u, "name"),
            u => u.GetProperty("suggestions").EnumerateArray().Select(s => Text(s, "label")).ToList());
        unmatched.Keys.Should().Equal("NCT00000000", "daratumumb", "Regeneron Pharma", "zzyzx");
        unmatched["NCT00000000"].Should().BeEmpty();
        unmatched["daratumumb"].Should().Contain("Daratumumab").And.HaveCountLessThanOrEqualTo(3);
        unmatched["Regeneron Pharma"].Should().Contain(l => l.StartsWith("REGN · Regeneron"));
        unmatched["zzyzx"].Should().BeEmpty();
        (await ListAsync(alice, "/api/workspaces/acme/follows")).Should().HaveCount(6, "AstraZeneca was followed before");

        foreach (var names in new[] { [], [" "], [new string('x', 201)], Enumerable.Repeat("a", 101).ToArray() })
            (await alice.PostAsJsonAsync(list, new { names })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await factory.SignedIn("Eve").PostAsJsonAsync(list, new { names = new[] { "heart" } })).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task SavedViews_FollowTheRolesTable_AndStayInTheirWorkspace()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var (alice, bob, carol, dave) = await TeamAsync(factory);
        var personal = await PersonalAsync(alice);

        // A Member saves a view with a subject filter carried over from Network to Body.
        var created = await CreatedAsync(await bob.PostAsJsonAsync("/api/workspaces/acme/views", new
        {
            name = "  Heart   trials ",
            query = new { lens = "body", structure = "heart", q = " gene therapy ", domains = new[] { "food", "biopharma" }, subject = AbbVie, since = "all" }
        }));
        created.GetProperty("name").GetString().Should().Be("Heart trials");
        created.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        created.GetProperty("createdBy").GetProperty("name").GetString().Should().Be("Bob");
        var query = created.GetProperty("query");
        query.GetProperty("lens").GetString().Should().Be("body");
        query.GetProperty("q").GetString().Should().Be("gene therapy");
        query.GetProperty("domains").EnumerateArray().Select(d => d.GetString()).Should().Equal("biopharma", "food");
        query.GetProperty("subject").GetString().Should().Be(AbbVie);
        query.GetProperty("since").GetString().Should().Be("all");
        var id = created.GetProperty("id").GetString();

        var network = await CreatedAsync(await bob.PostAsJsonAsync("/api/workspaces/acme/views", new { name = "AbbVie network", query = new { lens = "network", subject = AbbVie } }));
        network.GetProperty("query").GetProperty("subject").GetString().Should().Be(AbbVie);
        network.GetProperty("query").GetProperty("since").GetString().Should().Be("all", "a view saved without a window keeps Explore's default, all time");
        (await CreatedAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/views", new { name = "Production", query = new { lens = "production" } })))
            .GetProperty("query").GetProperty("lens").GetString().Should().Be("production");

        // Queries are checked like Explore's filters; names are unique ignoring case.
        foreach (var (body, filter) in new[]
                 {
                     ("{\"name\":\"x\",\"query\":{\"lens\":\"bioprocess\"}}", "lens"),
                     ("{\"name\":\"x\",\"query\":{\"structure\":\"imaginary\"}}", "structure"),
                     ("{\"name\":\"x\",\"query\":{\"domains\":[\"astrology\"]}}", "domains"),
                     ("{\"name\":\"x\",\"query\":{\"since\":\"2w\"}}", "since"),
                     ("{\"name\":\"x\",\"query\":{\"lens\":\"network\",\"subject\":\"organization-0000000000000000\"}}", "subject"),
                     ("{\"name\":\"x\",\"query\":{\"lens\":\"globe\",\"place\":\"1.0000,1.0000\"}}", "place")
                 })
        {
            var refused = await bob.PostAsync("/api/workspaces/acme/views", Json(body));
            refused.StatusCode.Should().Be(HttpStatusCode.BadRequest, body);
            var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
            problem.GetProperty("type").GetString().Should().Be("explore-filter");
            problem.GetProperty("filter").GetString().Should().Be(filter);
        }
        foreach (var body in new[]
                 {
                     "{\"name\":\"\"}", "{\"name\":\"" + new string('n', 121) + "\"}", "{\"name\":\"x\",\"query\":{\"company\":\"../x\"}}",
                     "{\"name\":\"x\",\"query\":{\"item\":\"ctg-nct07911553\"}}", "{\"name\":\"x\",\"owner\":\"y\"}"
                 })
            (await bob.PostAsync("/api/workspaces/acme/views", Json(body))).StatusCode.Should().Be(HttpStatusCode.BadRequest, body);
        var taken = await alice.PostAsJsonAsync("/api/workspaces/acme/views", new { name = "HEART TRIALS" });
        taken.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await taken.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString().Should().Be("view-name-taken");
        (await alice.PostAsJsonAsync($"/api/workspaces/{personal}/views", new { name = "Heart trials" })).StatusCode
            .Should().Be(HttpStatusCode.Created, "names are unique per workspace");

        // A Viewer reads and follows views but can't create or change them.
        (await carol.PostAsJsonAsync("/api/workspaces/acme/views", new { name = "Mine" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var asViewer = await ListAsync(carol, "/api/workspaces/acme/views");
        asViewer.Select(v => v.GetProperty("name").GetString()).Should().Equal("AbbVie network", "Heart trials", "Production");
        asViewer.Should().OnlyContain(v => !v.GetProperty("canEdit").GetBoolean());
        (await carol.PutAsJsonAsync($"/api/workspaces/acme/views/{id}", new { name = "Renamed" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await carol.DeleteAsync($"/api/workspaces/acme/views/{id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var carolsFollow = await OkAsync(await carol.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "view", targetId = id!.ToUpperInvariant() }));
        carolsFollow.GetProperty("targetId").GetString().Should().Be(id, "view ids are stored in one form");
        carolsFollow.GetProperty("label").GetString().Should().Be("Heart trials");
        (await carol.PostAsJsonAsync($"/api/workspaces/{await PersonalAsync(carol)}/follows", new { kind = "view", targetId = id }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "the view isn't in that workspace");

        // Members change only their own views; Admins and Owners change any.
        var alicesView = (await ListAsync(alice, "/api/workspaces/acme/views")).Single(v => v.GetProperty("name").GetString() == "Production");
        alicesView.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        (await ListAsync(bob, "/api/workspaces/acme/views")).Single(v => v.GetProperty("name").GetString() == "Production")
            .GetProperty("canEdit").GetBoolean().Should().BeFalse();
        (await bob.PutAsJsonAsync($"/api/workspaces/acme/views/{alicesView.GetProperty("id").GetString()}", new { name = "Mine now" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bob.DeleteAsync($"/api/workspaces/acme/views/{alicesView.GetProperty("id").GetString()}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ListAsync(dave, "/api/workspaces/acme/views")).Should().OnlyContain(v => v.GetProperty("canEdit").GetBoolean());
        var renamed = await OkAsync(await dave.PutAsJsonAsync($"/api/workspaces/acme/views/{id}", new { name = "Cardiology" }));
        renamed.GetProperty("name").GetString().Should().Be("Cardiology");
        renamed.GetProperty("query").GetProperty("structure").GetString().Should().Be("heart", "a rename keeps the query");
        renamed.GetProperty("createdBy").GetProperty("name").GetString().Should().Be("Bob");
        (await ListAsync(carol, "/api/workspaces/acme/follows")).Single().GetProperty("label").GetString().Should().Be("Cardiology");
        var requeried = await OkAsync(await bob.PutAsJsonAsync($"/api/workspaces/acme/views/{id}",
            new { name = "Cardiology", query = new { lens = "markets", company = "AZN" } }));
        requeried.GetProperty("query").GetProperty("company").GetString().Should().Be("AZN");
        requeried.GetProperty("query").GetProperty("structure").ValueKind.Should().Be(JsonValueKind.Null);
        (await bob.PutAsJsonAsync($"/api/workspaces/acme/views/{id}", new { name = "abbvie NETWORK" })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // A view is found only through its own workspace.
        (await alice.PutAsJsonAsync($"/api/workspaces/{personal}/views/{id}", new { name = "Moved" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.DeleteAsync($"/api/workspaces/{personal}/views/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ListAsync(alice, $"/api/workspaces/{personal}/views")).Should().ContainSingle();
        (await bob.PutAsJsonAsync($"/api/workspaces/acme/views/{Guid.NewGuid()}", new { name = "Nothing" })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // A creator who becomes a Viewer can no longer change their view.
        bob = await factory.SignInAsync("Bob", ClaimWorkspace.Team("viewer"));
        (await ListAsync(bob, "/api/workspaces/acme/views")).Should().OnlyContain(v => !v.GetProperty("canEdit").GetBoolean());
        (await bob.PutAsJsonAsync($"/api/workspaces/acme/views/{id}", new { name = "Still mine?" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Deleting a view deletes everyone's follows of it.
        var deleted = await OkAsync(await alice.DeleteAsync($"/api/workspaces/acme/views/{id}"));
        deleted.GetProperty("id").GetString().Should().Be(id);
        (await ListAsync(carol, "/api/workspaces/acme/follows")).Should().BeEmpty();
        (await alice.DeleteAsync($"/api/workspaces/acme/views/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task New_ShowsFollowedRecordsSinceTheMarker_PagesFromItsWindow_AndTheBadgeIsCapped()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var (alice, _, _, _) = await TeamAsync(factory);
        var personal = await PersonalAsync(alice);
        var w = $"/api/workspaces/{personal}";

        var empty = await OkAsync(await alice.GetAsync($"{w}/new"));
        empty.GetProperty("total").GetInt32().Should().Be(0);
        empty.GetProperty("groups").GetArrayLength().Should().Be(0);
        empty.GetProperty("seenUpTo").ValueKind.Should().Be(JsonValueKind.Null);

        var azn = (await OkAsync(await alice.PostAsJsonAsync($"{w}/follows", new { kind = "company", targetId = "AZN" }))).GetProperty("id").GetString();
        var abbvie = (await OkAsync(await alice.PostAsJsonAsync($"{w}/follows", new { kind = "subject", targetId = AbbVie }))).GetProperty("id").GetString();
        var view = await CreatedAsync(await alice.PostAsJsonAsync($"{w}/views", new { name = "CRISPR", query = new { lens = "network", q = "CRISPR", since = "30d" } }));
        var crispr = (await OkAsync(await alice.PostAsJsonAsync($"{w}/follows", new { kind = "view", targetId = view.GetProperty("id").GetString() })))
            .GetProperty("id").GetString();

        // Before the first visit New looks back 7 days; the bundled records were first seen weeks ago.
        (await OkAsync(await alice.GetAsync($"{w}/new/count"))).GetProperty("count").GetInt32().Should().Be(0);
        var firstVisit = await OkAsync(await alice.GetAsync($"{w}/new"));
        firstVisit.GetProperty("since").GetDateTimeOffset().Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(-7), TimeSpan.FromMinutes(1));

        // They arrive again: first seen between six and four days ago, a microsecond apart as stored.
        await database.ExecuteAsync(
            """UPDATE "Developments" SET "FirstSeenAt" = "FirstSeenAt" + (now() - interval '6 days' - timestamptz '2026-11-02T00:00:00Z')""");
        var count = (await OkAsync(await alice.GetAsync($"{w}/new/count"))).GetProperty("count").GetInt32();
        count.Should().BeInRange(6, 100);

        // However old the marker, New looks back at most a year.
        var marker = await OkAsync(await alice.PostAsJsonAsync($"{w}/new/seen", new { upTo = "2025-06-01T00:00:00+02:00" }));
        marker.GetProperty("seenUpTo").GetDateTimeOffset().Should().Be(DateTimeOffset.Parse("2025-05-31T22:00:00Z"));
        (await alice.PostAsJsonAsync($"{w}/new/seen", new { until = "2026-06-01T00:00:00Z" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "it has no such field");
        (await OkAsync(await alice.GetAsync($"{w}/new/count"))).GetProperty("count").GetInt32().Should().Be(count);

        var response = await alice.GetAsync($"{w}/new?limit=5");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var first = await response.Content.ReadFromJsonAsync<JsonElement>();
        first.GetProperty("since").GetDateTimeOffset().Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(-365), TimeSpan.FromMinutes(1));
        first.GetProperty("countsFrom").ValueKind.Should().Be(JsonValueKind.Null, "the window holds fewer developments than a read examines");
        var total = first.GetProperty("total").GetInt32();
        total.Should().Be(count);
        var groups = first.GetProperty("groups").EnumerateArray().ToList();
        groups.Select(g => g.GetProperty("followId").GetString()).Should().BeEquivalentTo([azn, abbvie, crispr]);
        groups.Single(g => g.GetProperty("followId").GetString() == crispr).GetProperty("label").GetString().Should().Be("CRISPR");
        groups.Sum(g => g.GetProperty("count").GetInt32()).Should().BeGreaterThanOrEqualTo(total);
        var items = first.GetProperty("items").EnumerateArray().ToList();
        items.Should().HaveCount(5);
        items.Should().OnlyContain(i => i.GetProperty("followIds").GetArrayLength() > 0);
        items.Select(i => i.GetProperty("firstSeenAt").GetDateTimeOffset()).Should().BeInDescendingOrder();
        items[0].GetProperty("summary").GetString()!.Length.Should().BeLessThanOrEqualTo(280);
        items[0].TryGetProperty("structureIds", out _).Should().BeTrue("items are Explore cards");
        var cursor = first.GetProperty("nextCursor").GetString();
        cursor.Should().NotBeNull();

        // Explicitly acknowledging New sends the timestamp back exactly as the API wrote it.
        var newest = items[0].GetProperty("firstSeenAt").GetString();
        var seen = await OkAsync(await alice.PostAsJsonAsync($"{w}/new/seen", new { upTo = newest }));
        seen.GetProperty("seenUpTo").GetDateTimeOffset().Should().Be(DateTimeOffset.Parse(newest!));
        (await OkAsync(await alice.GetAsync($"{w}/new/count"))).GetProperty("count").GetInt32().Should().Be(0);

        // Later pages keep the window they started with.
        var second = await OkAsync(await alice.GetAsync($"{w}/new?limit=5&cursor={Uri.EscapeDataString(cursor!)}"));
        second.GetProperty("total").GetInt32().Should().Be(total);
        second.GetProperty("groups").ValueKind.Should().Be(JsonValueKind.Null);
        second.GetProperty("items").GetArrayLength().Should().Be(Math.Min(5, total - 5));
        second.GetProperty("items")[0].GetProperty("id").GetString().Should().NotBe(items[4].GetProperty("id").GetString());

        var now = await OkAsync(await alice.GetAsync($"{w}/new"));
        now.GetProperty("total").GetInt32().Should().Be(0);
        now.GetProperty("since").GetString().Should().Be(now.GetProperty("seenUpTo").GetString(), "a recent marker starts the window");

        // A cursor can't reach further back than a year either.
        await database.ExecuteAsync("""UPDATE "Developments" SET "FirstSeenAt" = now() - interval '400 days' WHERE "Id" = 'ctg-nct07911553'""");
        var crafted = new NewCursor(DateTimeOffset.UnixEpoch, DateTimeOffset.UtcNow.AddMinutes(1), "a", 1).Encode();
        var reach = await OkAsync(await alice.GetAsync($"{w}/new?limit=100&cursor={crafted}"));
        reach.GetProperty("since").GetDateTimeOffset().Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(-365), TimeSpan.FromMinutes(1));
        reach.GetProperty("items").EnumerateArray().Should().NotBeEmpty()
            .And.NotContain(i => i.GetProperty("id").GetString() == "ctg-nct07911553");

        // The marker never moves back, and never past now.
        (await OkAsync(await alice.PostAsJsonAsync($"{w}/new/seen", new { upTo = "2026-11-02T00:00:00Z" })))
            .GetProperty("seenUpTo").GetDateTimeOffset().Should().Be(DateTimeOffset.Parse(newest!), "it never moves back");
        // At most the newest first-seen time: never past a batch still being written.
        (await OkAsync(await alice.PostAsJsonAsync($"{w}/new/seen", new { upTo = "2999-01-01T00:00:00Z" })))
            .GetProperty("seenUpTo").GetDateTimeOffset().Should().Be(DateTimeOffset.UnixEpoch.AddTicks(10 * await database.ScalarAsync(
                """SELECT (extract(epoch FROM max("FirstSeenAt")) * 1000000)::bigint FROM "Developments" """)));

        // The badge counts no further than 100.
        await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "domain", targetId = "biopharma" }));
        (await OkAsync(await alice.GetAsync("/api/workspaces/acme/new/count"))).GetProperty("count").GetInt32().Should().Be(100);
        (await OkAsync(await alice.GetAsync("/api/workspaces/acme/new"))).GetProperty("total").GetInt32().Should().BeGreaterThan(100);

        foreach (var bad in new[] { "limit=0", "limit=101", "cursor=bm90LWEtY3Vyc29y" })
            (await alice.GetAsync($"{w}/new?{bad}")).StatusCode.Should().Be(HttpStatusCode.BadRequest, bad);
        (await alice.PostAsJsonAsync($"{w}/new/seen", new { })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await alice.PostAsJsonAsync($"{w}/new/seen", new { upTo = "yesterday" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [PostgresFact]
    public async Task WatchingARecord_ListsItsChangesInNew_OnItsPage_AndInTheBadge_UntilSeen()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var (alice, bob, _, _) = await TeamAsync(factory);
        const string id = "ctg-nct07911553";

        var watch = await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "development", targetId = id }));
        watch.GetProperty("kind").GetString().Should().Be("development");
        watch.GetProperty("label").GetString().Should().NotBeNullOrEmpty("a watch is labelled with the record's title");
        foreach (var target in new[] { "ctg-nct00000000", "not a development id" })
        {
            var refused = await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "development", targetId = target });
            refused.StatusCode.Should().Be(HttpStatusCode.BadRequest, target);
            (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString().Should().Be("follow-target");
        }

        (await OkAsync(await alice.GetAsync("/api/workspaces/acme/new/count"))).GetProperty("count").GetInt32().Should().Be(0);
        await database.ExecuteAsync($"""
            INSERT INTO "DevelopmentChanges" ("DevelopmentId", "DetectedAt", "Field", "Before", "After")
            VALUES ('{id}', now() - interval '1 minute', 'status', 'NOT_YET_RECRUITING', 'RECRUITING'),
                   ('{id}', now() - interval '30 days', 'enrollment', '100', '120')
            """);

        (await OkAsync(await alice.GetAsync("/api/workspaces/acme/new/count"))).GetProperty("count").GetInt32().Should().Be(1);
        var news = await OkAsync(await alice.GetAsync("/api/workspaces/acme/new"));
        news.GetProperty("total").GetInt32().Should().Be(0, "nothing new arrived; one watched record changed");
        var changed = news.GetProperty("changes").EnumerateArray().Should().ContainSingle().Subject;
        changed.GetProperty("id").GetString().Should().Be(id);
        changed.GetProperty("followIds").EnumerateArray().Select(f => f.GetString()).Should().Equal(watch.GetProperty("id").GetString());
        var change = changed.GetProperty("changes").EnumerateArray().Should().ContainSingle("the older change is before the window").Subject;
        change.GetProperty("field").GetString().Should().Be("status");
        change.GetProperty("before").GetString().Should().Be("NOT_YET_RECRUITING");
        change.GetProperty("after").GetString().Should().Be("RECRUITING");

        // The record's page lists every change, newest first, for anyone who can read it.
        var record = await OkAsync(await bob.GetAsync($"/api/workspaces/acme/explore/developments/{id}"));
        record.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("field").GetString()).Should().Equal("status", "enrollment");
        // Watches are personal.
        (await OkAsync(await bob.GetAsync("/api/workspaces/acme/new"))).GetProperty("changes").GetArrayLength().Should().Be(0);

        var seen = await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/new/seen", new { upTo = changed.GetProperty("latestAt").GetString() }));
        seen.GetProperty("seenUpTo").GetString().Should().Be(changed.GetProperty("latestAt").GetString());
        (await OkAsync(await alice.GetAsync("/api/workspaces/acme/new/count"))).GetProperty("count").GetInt32().Should().Be(0);
        (await OkAsync(await alice.GetAsync("/api/workspaces/acme/new"))).GetProperty("changes").GetArrayLength().Should().Be(0);
    }

    /// <summary>Alice owns team <c>acme</c>; Bob is a Member, Carol a Viewer, Dave an Admin.</summary>
    [PostgresFact]
    public async Task ReviewIsPrivate_AndBothStreamsResumeAcrossTiedBatchesWithoutSwallowingNewerChanges()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var (alice, _, viewer, _) = await TeamAsync(factory);
        const string team = "/api/workspaces/acme";
        var personal = "/api/workspaces/" + await PersonalAsync(viewer);
        foreach (var (client, workspace) in new[] { (alice, team), (viewer, team), (viewer, personal) })
            await OkAsync(await client.PostAsJsonAsync($"{workspace}/follows", new { kind = "domain", targetId = "biopharma" }));

        await database.ExecuteAsync("""
            WITH arrivals AS (
              UPDATE "Developments" SET "FirstSeenAt" = now() - interval '2 hours'
              WHERE "Id" IN (SELECT "Id" FROM "Developments" WHERE 'biopharma' = ANY("Domains") ORDER BY "Id" LIMIT 55)
              RETURNING "Id")
            INSERT INTO "DevelopmentChanges" ("DevelopmentId", "DetectedAt", "Field", "Before", "After")
            SELECT "Id", now() - age, 'enrollment', '1', '2'
            FROM arrivals CROSS JOIN (VALUES (interval '1 hour'), (interval '90 minutes')) times(age)
            """);
        async Task<JsonElement> Read(HttpClient client, string workspace, string? cursor = null) =>
            await OkAsync(await client.GetAsync($"{workspace}/new?limit=5" + (cursor is null ? "" : $"&cursor={cursor}")));
        var first = await Read(viewer, team);
        first.GetProperty("total").GetInt32().Should().Be(55);
        first.GetProperty("items").GetArrayLength().Should().Be(5);
        var changes = first.GetProperty("changes");
        changes.GetArrayLength().Should().Be(50);
        var id = changes[0].GetProperty("id").GetString();
        var upTo = changes[0].GetProperty("latestAt").GetString();
        var snapshot = first.GetProperty("snapshotAt").GetString();
        var arrival = first.GetProperty("items")[0];
        arrival.GetProperty("id").GetString().Should().Be(id);
        (await Read(viewer, team)).GetProperty("seenUpTo").ValueKind.Should().Be(JsonValueKind.Null);

        var review = new { id, kind = "change", upTo };
        await OkAsync(await viewer.PostAsJsonAsync($"{team}/new/review", review));
        await OkAsync(await viewer.PostAsJsonAsync($"{team}/new/review", review));
        var resumed = await Read(viewer, team);
        resumed.GetProperty("changes")[0].GetProperty("id").GetString().Should().NotBe(id);
        resumed.GetProperty("items")[0].GetProperty("id").GetString().Should().Be(id);
        (await Read(alice, team)).GetProperty("changes")[0].GetProperty("id").GetString().Should().Be(id);
        (await Read(viewer, personal)).GetProperty("changes")[0].GetProperty("id").GetString().Should().Be(id);
        await OkAsync(await viewer.PostAsJsonAsync($"{team}/new/review",
            new { id, kind = "arrival", upTo = arrival.GetProperty("firstSeenAt").GetString() }));
        (await Read(viewer, team)).GetProperty("total").GetInt32().Should().Be(54);
        var outsider = factory.SignedIn("Outsider");
        (await outsider.PostAsJsonAsync($"{team}/new/review", review)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await viewer.PostAsJsonAsync($"{team}/new/review", new { id, kind = "change", upTo = "2999-01-01T00:00:00Z" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // A new update to a reviewed record cannot move the boundary, or appear on an older page.
        await database.ExecuteAsync($"""
            INSERT INTO "DevelopmentChanges" ("DevelopmentId", "DetectedAt", "Field", "Before", "After")
            VALUES ('{id}', now(), 'enrollment', '2', '3')
            """);
        var second = await Read(viewer, team, first.GetProperty("nextChangesCursor").GetString());
        var remaining = second.GetProperty("changes").EnumerateArray().ToList();
        remaining.Should().HaveCount(5);
        changes.EnumerateArray().Concat(remaining).Select(c => c.GetProperty("id").GetString()).Should().OnlyHaveUniqueItems();
        second.GetProperty("nextChangesCursor").ValueKind.Should().Be(JsonValueKind.Null);
        second.GetProperty("snapshotAt").GetString().Should().Be(snapshot);
        var nextArrivals = await Read(viewer, team, first.GetProperty("nextCursor").GetString());
        nextArrivals.GetProperty("snapshotAt").GetString().Should().Be(snapshot);
        nextArrivals.GetProperty("items").GetArrayLength().Should().Be(5);

        var newer = (await Read(viewer, team)).GetProperty("changes")[0];
        newer.GetProperty("id").GetString().Should().Be(id);
        newer.GetProperty("changes").GetArrayLength().Should().Be(1);
        await OkAsync(await viewer.PostAsJsonAsync($"{team}/new/seen", new { upTo = snapshot }));
        (await OkAsync(await viewer.GetAsync($"{team}/new/count"))).GetProperty("count").GetInt32().Should().Be(1);
        (await Read(viewer, team)).GetProperty("total").GetInt32().Should().Be(0);
        (await database.ScalarAsync("""SELECT count(*) FROM "FeedReviews" """)).Should().Be(0);
    }

    /// <summary>Team <c>acme</c>: Alice owns it, Bob is a Member, Carol a Viewer and Dave an Admin.</summary>
    private static async Task<(HttpClient Alice, HttpClient Bob, HttpClient Carol, HttpClient Dave)> TeamAsync(BiostoxApiFactory factory) =>
        (await factory.SignInAsync("Alice", ClaimWorkspace.Team("owner")),
         await factory.SignInAsync("Bob", ClaimWorkspace.Team("member")),
         await factory.SignInAsync("Carol", ClaimWorkspace.Team("viewer")),
         await factory.SignInAsync("Dave", ClaimWorkspace.Team("admin")));

    private static async Task<string> PersonalAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/workspaces")).EnumerateArray()
        .Single(w => w.GetProperty("kind").GetString() == "Personal").GetProperty("slug").GetString()!;

    private static string Text(JsonElement element, string property) => element.GetProperty(property).GetString()!;

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<JsonElement> CreatedAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Created, body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<List<JsonElement>> ListAsync(HttpClient client, string path) =>
        (await OkAsync(await client.GetAsync(path))).EnumerateArray().ToList();

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static BiostoxApiFactory Factory(TemporaryDatabase database) =>
        new(database: database);
}
