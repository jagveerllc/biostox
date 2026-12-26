using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Follows;

/// <summary>
/// Private feeds over HTTP on a migrated, seeded database (docs/workspaces.md "Feeds"): a feed's URL works without
/// signing in, but every read checks its person again, so a removed member, a deleted view or a revoked feed stops at
/// once; feeds are personal, limited, cacheable and rate-limited per feed. Needs <c>BIOSTOX_TEST_POSTGRES</c>.
/// </summary>
public sealed class AlertFeedsApiTests
{
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";

    /// <summary>The bundled records first seen in the last minutes, one second apart, newest first in their old order.</summary>
    internal const string Arrive = """
        UPDATE "Developments" d SET "FirstSeenAt" = now() - interval '1 second' * x.n
        FROM (SELECT "Id", row_number() OVER (ORDER BY "FirstSeenAt" DESC, "Id") AS n FROM "Developments") x
        WHERE x."Id" = d."Id"
        """;

    [PostgresFact]
    public async Task Feeds_ListNewAndSavedViews_ForTheirPersonOnly_AndCheckAccessOnEveryRead()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var (alice, bob, carol) = await TeamAsync(factory);
        await database.ExecuteAsync(Arrive);
        var anonymous = factory.CreateClient();

        await OkAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "domain", targetId = "biopharma" }));
        var created = await CreatedAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/feeds", new { kind = "new" }));
        var secret = created.GetProperty("secret").GetString()!;
        var path = created.GetProperty("path").GetString()!;
        path.Should().Be($"/api/feeds/{secret}");
        var feed = created.GetProperty("feed");
        feed.GetProperty("name").GetString().Should().Be("New");
        feed.GetProperty("kind").GetString().Should().Be("new");
        feed.GetProperty("prefix").GetString().Should().Be(secret[..16]);
        var feedId = feed.GetProperty("id").GetString();

        // The list never holds the secret again.
        var listed = (await OkAsync(await alice.GetAsync("/api/workspaces/acme/feeds"))).EnumerateArray().Should().ContainSingle().Subject;
        listed.GetRawText().Should().NotContain(secret[16..]);
        listed.GetProperty("lastReadAt").ValueKind.Should().Be(JsonValueKind.Null);
        (await OkAsync(await bob.GetAsync("/api/workspaces/acme/feeds"))).GetArrayLength().Should().Be(0, "feeds are personal");
        (await database.TextAsync("""SELECT "TokenHash" FROM "AlertFeeds" """)).Should().NotContain(secret[13..]).And.HaveLength(64);

        // Read without signing in: Alice's New, as Atom.
        var response = await anonymous.GetAsync(path);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/atom+xml");
        response.Headers.CacheControl!.Private.Should().BeTrue();
        response.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromMinutes(5));
        response.Headers.GetValues("X-Robots-Tag").Should().ContainSingle("noindex, nofollow");
        var etag = response.Headers.ETag!;
        var atom = XDocument.Parse(await response.Content.ReadAsStringAsync()).Root!;
        atom.Element(Atom + "title")!.Value.Should().Be("New in Acme · Biostox");
        atom.Elements(Atom + "link").Single(l => (string?)l.Attribute("rel") == "alternate").Attribute("href")!.Value
            .Should().Be($"{TestAccounts.PublicUrl}/w/acme/new");
        var entries = atom.Elements(Atom + "entry").ToList();
        entries.Should().HaveCount(50, "a feed lists the newest 50 records that arrived");
        entries.Should().OnlyContain(e => e.Elements(Atom + "link").First().Attribute("href")!.Value.StartsWith($"{TestAccounts.PublicUrl}/w/acme/d/"));
        entries.Should().OnlyContain(e => e.Element(Atom + "summary")!.Value.Contains("Matches: Biopharma"));
        (await alice.GetAsync("/api/workspaces/acme/feeds")).Content.ReadAsStringAsync().Result.Should().Contain("\"lastReadAt\":\"");

        // Unchanged: 304.
        var again = new HttpRequestMessage(HttpMethod.Get, path);
        again.Headers.IfNoneMatch.Add(etag);
        (await anonymous.SendAsync(again)).StatusCode.Should().Be(HttpStatusCode.NotModified);

        // A saved view's feed lists what its filters match, and opens Explore with them.
        var view = await CreatedAsync(await bob.PostAsJsonAsync("/api/workspaces/acme/views", new { name = "Heart", query = new { lens = "body", structure = "heart" } }));
        var viewId = view.GetProperty("id").GetString();
        var bobs = await CreatedAsync(await bob.PostAsJsonAsync("/api/workspaces/acme/feeds", new { kind = "view", viewId }));
        bobs.GetProperty("feed").GetProperty("name").GetString().Should().Be("Heart");
        var viewAtom = await AtomAsync(anonymous, bobs.GetProperty("path").GetString()!);
        viewAtom.Element(Atom + "title")!.Value.Should().Be("Heart · Acme · Biostox");
        viewAtom.Elements(Atom + "link").Single(l => (string?)l.Attribute("rel") == "alternate").Attribute("href")!.Value
            .Should().Be($"{TestAccounts.PublicUrl}/w/acme/explore?structure=heart");
        viewAtom.Elements(Atom + "entry").Should().NotBeEmpty();

        // Her calendar: the studies she follows that are due, for a calendar app.
        await database.ExecuteAsync("""
            UPDATE "Developments" SET "Facts" = "Facts" || jsonb_build_object('status', 'RECRUITING', 'primaryCompletionDate', to_char(now() + interval '40 days', 'YYYY-MM-DD'))
            WHERE "Id" = (SELECT "Id" FROM "Developments" WHERE "Kind" = 'ClinicalStudy' AND 'biopharma' = ANY("Domains") ORDER BY "Id" LIMIT 1)
            """);
        var calendar = await CreatedAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/feeds", new { kind = "calendar" }));
        calendar.GetProperty("feed").GetProperty("name").GetString().Should().Be("Calendar");
        calendar.GetProperty("path").GetString().Should().Be($"/api/feeds/{calendar.GetProperty("secret").GetString()}.ics");
        var events = await anonymous.GetAsync(calendar.GetProperty("path").GetString());
        events.Content.Headers.ContentType!.ToString().Should().Be("text/calendar; charset=utf-8");
        (await events.Content.ReadAsStringAsync()).Replace("\r\n ", "", StringComparison.Ordinal).Should().StartWith("BEGIN:VCALENDAR\r\n")
            .And.Contain($"DTSTART;VALUE=DATE:{DateTime.UtcNow.AddDays(40):yyyyMMdd}\r\n").And.Contain("You follow: Biopharma");

        // What a feed may name.
        foreach (var body in new object[]
                 {
                     new { kind = "view" }, new { kind = "planet" }, new { kind = "new", viewId }, new { kind = "calendar", viewId },
                     new { kind = "view", viewId = Guid.Empty }
                 })
            (await alice.PostAsJsonAsync("/api/workspaces/acme/feeds", body)).StatusCode.Should().Be(HttpStatusCode.BadRequest, JsonSerializer.Serialize(body));
        var missing = await alice.PostAsJsonAsync("/api/workspaces/acme/feeds", new { kind = "view", viewId = Guid.NewGuid() });
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString().Should().Be("feed-target");

        // Someone else's feed isn't there to revoke; unknown and malformed secrets are all 404.
        (await bob.DeleteAsync($"/api/workspaces/acme/feeds/{feedId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        foreach (var bad in new[] { "/api/feeds/biostox_feed_" + new string('A', 43), "/api/feeds/nothing", "/api/feeds/" + secret + "x" })
            (await anonymous.GetAsync(bad)).StatusCode.Should().Be(HttpStatusCode.NotFound, bad);

        // Outside the workspace there are no feeds.
        var outsider = factory.SignedIn("Eve");
        (await outsider.GetAsync("/api/workspaces/acme/feeds")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.PostAsJsonAsync("/api/workspaces/acme/feeds", new { kind = "new" })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Bob is taken out of the team: his feed stops at the next read, and is gone.
        await factory.SignInAsync("Bob");
        (await anonymous.GetAsync(bobs.GetProperty("path").GetString())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await database.ScalarAsync("""SELECT count(*) FROM "AlertFeeds" WHERE "UserId" = (SELECT "Id" FROM "Users" WHERE "Sub" = 'user|bob')""")).Should().Be(0);

        // Deleting a view ends its feeds.
        var carols = await CreatedAsync(await carol.PostAsJsonAsync("/api/workspaces/acme/feeds", new { kind = "view", viewId }));
        (await anonymous.GetAsync(carols.GetProperty("path").GetString())).StatusCode.Should().Be(HttpStatusCode.OK);
        (await alice.DeleteAsync($"/api/workspaces/acme/views/{viewId}")).EnsureSuccessStatusCode();
        (await anonymous.GetAsync(carols.GetProperty("path").GetString())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await OkAsync(await carol.GetAsync("/api/workspaces/acme/feeds"))).GetArrayLength().Should().Be(0);

        // Revoking ends one at once.
        (await OkAsync(await alice.DeleteAsync($"/api/workspaces/acme/feeds/{feedId}"))).GetProperty("id").GetString().Should().Be(feedId);
        (await anonymous.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.DeleteAsync($"/api/workspaces/acme/feeds/{feedId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task Feeds_AreLimitedPerPerson_AndReadsPerAddress()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var (alice, _, _) = await TeamAsync(factory);
        var anonymous = factory.CreateClient();

        var paths = new List<string>();
        for (var i = 0; i < 20; i++)
            paths.Add((await CreatedAsync(await alice.PostAsJsonAsync("/api/workspaces/acme/feeds", new { kind = "new" }))).GetProperty("path").GetString()!);
        var refused = await alice.PostAsJsonAsync("/api/workspaces/acme/feeds", new { kind = "new" });
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await refused.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("type").GetString().Should().Be("feed-limit");
        problem.GetProperty("max").GetInt32().Should().Be(20);

        for (var i = 0; i < 60; i++)
            (await anonymous.GetAsync(paths[0])).StatusCode.Should().Be(HttpStatusCode.OK);
        var limited = await anonymous.GetAsync(paths[0]);
        limited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter.Should().NotBeNull();
    }

    [PostgresFact]
    public async Task Feeds_FollowThePlanAndTheTeam()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var ada = await factory.SignInAsync("Ada", Team);
        var anonymous = factory.CreateClient();
        await OkAsync(await ada.PostAsJsonAsync("/api/workspaces/acme/follows", new { kind = "domain", targetId = "biopharma" }));
        await database.ExecuteAsync(Arrive);
        var path = (await CreatedAsync(await ada.PostAsJsonAsync("/api/workspaces/acme/feeds", new { kind = "new" }))).GetProperty("path").GetString()!;
        (await AtomAsync(anonymous, path)).Elements(Atom + "entry").Should().HaveCount(50);

        // Nobody signs in here: the feed's next read asks Accounts what is still true.
        factory.Accounts.Away = true;
        factory.ForgetAnswers();
        (await anonymous.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        factory.Accounts.Away = false;

        Now(Team with { Product = "another", Revision = 2 });
        var excluded = await AtomAsync(anonymous, path);
        excluded.Element(Atom + "title")!.Value.Should().Be("Biostox feed", "a refused feed doesn't name its workspace");
        excluded.Elements(Atom + "entry").Should().ContainSingle()
            .Which.Element(Atom + "title")!.Value.Should().Be("This workspace's plan doesn't include Biostox");

        Now(Team with { Revision = 3 });
        (await AtomAsync(anonymous, path)).Elements(Atom + "entry").Should().HaveCount(50);

        Now();
        (await anonymous.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        void Now(params ClaimWorkspace[] teams)
        {
            factory.Accounts.Token("Ada", ClaimWorkspace.Claim([ClaimWorkspace.Personal("Ada"), .. teams]));
            factory.ForgetAnswers();
        }
    }

    private static readonly ClaimWorkspace Team = ClaimWorkspace.Team();

    private static async Task<XElement> AtomAsync(HttpClient client, string path)
    {
        var response = await client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return XDocument.Parse(body).Root!;
    }

    /// <summary>Alice owns team <c>acme</c>; Bob is a Member, Carol a Viewer.</summary>
    private static async Task<(HttpClient Alice, HttpClient Bob, HttpClient Carol)> TeamAsync(BiostoxApiFactory factory) =>
        (await factory.SignInAsync("Alice", ClaimWorkspace.Team("owner")), await factory.SignInAsync("Bob", ClaimWorkspace.Team("member")),
            await factory.SignInAsync("Carol", ClaimWorkspace.Team("viewer")));

    private static async Task<JsonElement> OkAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    internal static async Task<JsonElement> CreatedAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Created, body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static BiostoxApiFactory Factory(TemporaryDatabase database) =>
        new(database: database);
}
