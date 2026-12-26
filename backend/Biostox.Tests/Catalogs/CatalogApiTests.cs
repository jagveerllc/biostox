using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Application.Catalogs;
using Biostox.Domain.Catalogs;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Catalogs;

/// <summary>Catalogs on a freshly migrated and seeded database. Needs <c>BIOSTOX_TEST_POSTGRES</c>.</summary>
public sealed class CatalogApiTests
{
    private const int Seeded = 143;

    [PostgresFact]
    public async Task Browse_PagesTheWholeDirectoryInNameOrder_WithCountsOnTheFirstPage()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var client = factory.SignedIn();
        var w = await CatalogsAsync(client);

        var response = await client.GetAsync(w);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var first = await response.Content.ReadFromJsonAsync<JsonElement>();
        first.GetProperty("entries").GetInt32().Should().Be(Seeded);
        first.GetProperty("total").GetInt32().Should().Be(Seeded);
        first.GetProperty("updatedAt").GetDateTimeOffset().Should().Be(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
        first.GetProperty("tags").GetArrayLength().Should().Be(0, "tags belong to a selected catalog");
        var catalogs = first.GetProperty("catalogs").EnumerateArray().ToList();
        catalogs.Select(c => c.GetProperty("id").GetString()).Should().Equal(CatalogDefinitions.All.Select(c => c.Id));
        catalogs.Sum(c => c.GetProperty("count").GetInt32()).Should().BeGreaterThan(Seeded, "some entries are in two catalogs");
        catalogs.Single(c => c.GetProperty("id").GetString() == "ml-models").GetProperty("count").GetInt32().Should().Be(18);

        var ids = new List<string>();
        var names = new List<string>();
        var page = first;
        while (true)
        {
            foreach (var item in page.GetProperty("items").EnumerateArray())
            {
                ids.Add(item.GetProperty("id").GetString()!);
                names.Add(item.GetProperty("name").GetString()!);
            }
            if (page.GetProperty("nextCursor").GetString() is not { } cursor)
                break;
            page = await ReadAsync(await client.GetAsync($"{w}?cursor={Uri.EscapeDataString(cursor)}"));
            page.GetProperty("catalogs").ValueKind.Should().Be(JsonValueKind.Null, "counts come with the first page only");
            page.GetProperty("total").GetInt32().Should().Be(Seeded);
        }
        ids.Should().HaveCount(Seeded).And.OnlyHaveUniqueItems();
        names.Select(CatalogIdentity.SortKey).Should().BeInAscendingOrder(StringComparer.Ordinal);
        first.GetProperty("items").GetArrayLength().Should().Be(50);

        var item0 = first.GetProperty("items")[0];
        item0.GetProperty("memberships")[0].GetProperty("tags").GetArrayLength().Should().BeGreaterThan(0);
        item0.GetProperty("sources")[0].GetProperty("accessedOn").GetString().Should().MatchRegex("^[0-9]{4}-[0-9]{2}-[0-9]{2}$");
        item0.TryGetProperty("hidden", out var hidden).Should().BeTrue();
        hidden.ValueKind.Should().Be(JsonValueKind.Null, "only curators see the hidden flag");
    }

    [PostgresFact]
    public async Task Filters_SearchByWordPrefixOrNameSubstring_AndTagsWithinACatalog()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var client = factory.SignedIn();
        var w = await CatalogsAsync(client);

        var models = await ReadAsync(await client.GetAsync($"{w}?catalog=ml-models"));
        models.GetProperty("total").GetInt32().Should().Be(18);
        var tags = models.GetProperty("tags").EnumerateArray().ToDictionary(t => t.GetProperty("tag").GetString()!, t => t.GetProperty("count").GetInt32());
        tags.Keys.Should().BeInAscendingOrder(StringComparer.Ordinal);
        var structure = await ReadAsync(await client.GetAsync($"{w}?catalog=ml-models&tags=structure-prediction"));
        structure.GetProperty("total").GetInt32().Should().Be(tags["structure-prediction"]).And.BeLessThan(18);
        structure.GetProperty("tags").EnumerateArray().Single(t => t.GetProperty("tag").GetString() == "protein-design")
            .GetProperty("count").GetInt32().Should().Be(tags["protein-design"], "tag counts ignore the tag filter");
        var both = await ReadAsync(await client.GetAsync($"{w}?catalog=ml-models&tags=structure-prediction&tags=protein-design"));
        both.GetProperty("total").GetInt32().Should().BeLessThan(structure.GetProperty("total").GetInt32(), "tags AND together");

        // S2 F12: tags come with their labels, and a retired slug filters as the tag that replaced it.
        var software = await ReadAsync(await client.GetAsync($"{w}?catalog=open-source-software"));
        var labels = software.GetProperty("tags").EnumerateArray()
            .ToDictionary(t => t.GetProperty("tag").GetString()!, t => t.GetProperty("label").GetString()!);
        labels["industrial-biotech"].Should().Be("Industrial biotech");
        labels["single-cell"].Should().Be("Single-cell");
        labels.Keys.Should().NotContain(["industrial-biotechnology", "agriculture", "visualization"]);
        var membership = software.GetProperty("items")[0].GetProperty("memberships")[0];
        membership.GetProperty("tagLabels").EnumerateArray().Select(l => l.GetString())
            .Should().Equal(membership.GetProperty("tags").EnumerateArray().Select(t => CatalogTags.Label(t.GetString()!)));
        var industrial = (await ReadAsync(await client.GetAsync($"{w}?catalog=open-source-software&tags=industrial-biotech"))).GetProperty("total").GetInt32();
        industrial.Should().BeGreaterThan(0);
        (await ReadAsync(await client.GetAsync($"{w}?catalog=open-source-software&tags=industrial-biotechnology"))).GetProperty("total").GetInt32()
            .Should().Be(industrial);

        async Task<List<string>> Search(string query, string? catalog = null) =>
            (await ReadAsync(await client.GetAsync($"{w}?q={Uri.EscapeDataString(query)}{(catalog is null ? "" : "&catalog=" + catalog)}")))
                .GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!).ToList();
        (await Search("alpha")).Should().Contain(["alphafold-2", "alphafold-3"]);
        (await Search("fold")).Should().Contain("alphafold-3", "a search also matches inside names");
        (await Search("structure prediction", "ml-models")).Should().Contain("alphafold-2", "tags are searchable");
        (await Search("Isomorphic")).Should().BeEmpty("the long-form Bio.Dev text was not imported");
        (await Search("genome research")).Should().Contain("samtools", "organizations are searchable");
        (await Search("50%_'\":*")).Should().BeEmpty();
        var counted = await ReadAsync(await client.GetAsync($"{w}?q=alpha&catalog=ml-models"));
        counted.GetProperty("catalogs").EnumerateArray().Single(c => c.GetProperty("id").GetString() == "ml-models")
            .GetProperty("count").GetInt32().Should().Be(18, "catalog counts ignore the search");

        foreach (var (query, filter) in new[] { ("catalog=invented", "catalog"), ("tags=genomics", "tags") })
        {
            var bad = await client.GetAsync($"{w}?{query}");
            bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var problem = await bad.Content.ReadFromJsonAsync<JsonElement>();
            problem.GetProperty("type").GetString().Should().Be("catalog-filter");
            problem.GetProperty("filter").GetString().Should().Be(filter);
        }
        (await client.GetAsync($"{w}?cursor=bm9wZQ")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync($"{w}?q={new string('a', 201)}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var item = await ReadAsync(await client.GetAsync($"{w}/items/samtools"));
        item.GetProperty("origin").GetString().Should().Be("biodev");
        item.GetProperty("license").GetString().Should().Be("MIT");
        (await client.GetAsync($"{w}/items/unknown")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"{w}/items/..%2Fsecret")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync("/api/workspaces/someone-else/catalogs")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync("/api/workspaces/someone-else/catalogs/items/samtools")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task Suggestion_IsReviewedOnce_ApprovedAsANewEntry_AndHiddenEntriesLeaveEveryView()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var client = factory.SignedIn();
        var w = await CatalogsAsync(client);
        (await client.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("catalogCurator").GetBoolean().Should().BeTrue();

        // Text is kept as typed (the SPA shows it as text); the URL is only stored.
        var suggestion = await ReadAsync(await client.PostAsJsonAsync($"{w}/suggestions", new
        {
            name = "Tool <script>alert(1)</script>", url = "https://tool.example.org/", catalogId = "datasets",
            description = "Reference data.\n<img src=x onerror=alert(1)>"
        }));
        suggestion.GetProperty("status").GetString().Should().Be("pending");
        suggestion.GetProperty("name").GetString().Should().Be("Tool <script>alert(1)</script>");
        suggestion.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "id", "name", "url", "catalogId", "description", "status", "createdAt", "reviewedAt", "note", "itemId");
        var id = suggestion.GetProperty("id").GetString();

        var queue = await ReadAsync(await client.GetAsync("/api/curation/suggestions"));
        queue.GetProperty("items").EnumerateArray().Should().ContainSingle(s => s.GetProperty("id").GetString() == id);
        foreach (var body in new object[] { new { name = "x" }, new { url = "javascript:alert(1)", name = "x", catalogId = "datasets", description = "x" } })
            (await client.PostAsJsonAsync($"{w}/suggestions", body)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var approved = await ReadAsync(await client.PostAsJsonAsync($"/api/curation/suggestions/{id}/approve",
            new { catalogId = "datasets", tags = new[] { "reference-data" }, name = "Example Tool", organization = "Example Lab" }));
        approved.GetProperty("id").GetString().Should().Be("example-tool");
        approved.GetProperty("origin").GetString().Should().Be("suggestion");
        approved.GetProperty("website").GetString().Should().Be("https://tool.example.org/");
        approved.GetProperty("description").GetString().Should().Be("Reference data.\n<img src=x onerror=alert(1)>");
        approved.GetProperty("hidden").GetBoolean().Should().BeFalse();
        var again = await client.PostAsJsonAsync($"/api/curation/suggestions/{id}/approve", new { catalogId = "datasets", tags = new[] { "x" } });
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString().Should().Be("suggestion-reviewed");
        (await client.PostAsJsonAsync($"/api/curation/suggestions/{id}/reject", new { })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadAsync(await client.GetAsync("/api/curation/suggestions?status=approved"))).GetProperty("items")[0]
            .GetProperty("itemId").GetString().Should().Be("example-tool");

        var listed = await ReadAsync(await client.GetAsync($"{w}?catalog=datasets&q=example"));
        listed.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()).Should().Equal("example-tool");
        listed.GetProperty("entries").GetInt32().Should().Be(Seeded + 1);

        // The same tool again (its website, or a reviewed entry's name in the same catalog) can't become a second entry.
        foreach (var (url, name, catalog, existing) in new[]
                 {
                     ("https://www.tool.example.org", "Other", "datasets", "example-tool"),
                     ("https://example.org/", "SAMtools", "open-source-software", "samtools")
                 })
        {
            var duplicate = await ReadAsync(await client.PostAsJsonAsync($"{w}/suggestions", new { name, url, catalogId = catalog, description = "x" }));
            var conflict = await client.PostAsJsonAsync($"/api/curation/suggestions/{duplicate.GetProperty("id").GetString()}/approve",
                new { catalogId = catalog, tags = new[] { "genomics" }, license = "MIT" });
            conflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
            var problem = await conflict.Content.ReadFromJsonAsync<JsonElement>();
            problem.GetProperty("type").GetString().Should().Be("catalog-item-exists");
            problem.GetProperty("itemId").GetString().Should().Be(existing);
            var rejected = await ReadAsync(await client.PostAsJsonAsync($"/api/curation/suggestions/{duplicate.GetProperty("id").GetString()}/reject",
                new { note = "Already listed." }));
            rejected.GetProperty("status").GetString().Should().Be("rejected");
            rejected.GetProperty("note").GetString().Should().Be("Already listed.");
        }
        (await client.PostAsJsonAsync($"/api/curation/suggestions/{Guid.NewGuid()}/reject", new { })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Hidden: out of pages, counts, tags, search and the item route; listed for curators; back when shown.
        (await ReadAsync(await client.PostAsync("/api/curation/items/samtools/hide", null))).GetProperty("hidden").GetBoolean().Should().BeTrue();
        var withoutIt = await ReadAsync(await client.GetAsync($"{w}?catalog=open-source-software&q=samtools"));
        withoutIt.GetProperty("total").GetInt32().Should().Be(0);
        withoutIt.GetProperty("entries").GetInt32().Should().Be(Seeded);
        (await client.GetAsync($"{w}/items/samtools")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadAsync(await client.GetAsync("/api/curation/items/hidden"))).EnumerateArray()
            .Select(i => i.GetProperty("id").GetString()).Should().Equal("samtools");
        (await client.PostAsync("/api/curation/items/unknown/hide", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // A restart re-imports the bundled entries without bringing it back or duplicating anything.
        await using (var scope = factory.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<ICatalogSeedImporter>().ImportAsync()).Should().Be(0);
        (await client.GetAsync($"{w}/items/samtools")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadAsync(await client.PostAsync("/api/curation/items/samtools/unhide", null))).GetProperty("hidden").GetBoolean().Should().BeFalse();
        (await client.GetAsync($"{w}/items/samtools")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [PostgresFact]
    public async Task Suggestions_AreLimitedPerPerson_AcrossWorkspaces()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database);
        var client = factory.SignedIn("Ada", ClaimWorkspace.Team());
        var w = await CatalogsAsync(client);

        var results = await Task.WhenAll(Enumerable.Range(0, SuggestCatalogItem.DailyLimit).Select(i =>
            Suggest(client, i % 2 == 0 ? w : "/api/workspaces/acme/catalogs", i)));
        results.Should().OnlyContain(r => r == HttpStatusCode.OK);
        var over = await client.PostAsJsonAsync("/api/workspaces/acme/catalogs/suggestions",
            new { name = "One more", url = "https://more.example.org/", catalogId = "datasets", description = "x" });
        over.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        var problem = await over.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("type").GetString().Should().Be("suggestion-limit");
        problem.GetProperty("limit").GetInt32().Should().Be(SuggestCatalogItem.DailyLimit);
    }

    [PostgresFact]
    public async Task CurationRoutes_AnswerNotFound_ToSignedInPeopleWhoArentCurators()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(new()
        {
            ["Catalogs:Curators:0"] = "user|curator"
        }, database: database);
        var member = factory.SignedIn("Member");
        var curator = factory.SignedIn("Curator");

        (await member.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("catalogCurator").GetBoolean().Should().BeFalse();
        (await curator.GetFromJsonAsync<JsonElement>("/api/me")).GetProperty("catalogCurator").GetBoolean().Should().BeTrue();
        var slug = (await member.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        var suggestion = await ReadAsync(await member.PostAsJsonAsync($"/api/workspaces/{slug}/catalogs/suggestions",
            new { name = "Tool", url = "https://tool.example.org/", catalogId = "datasets", description = "x" }));
        var id = suggestion.GetProperty("id").GetString();

        foreach (var response in new[]
        {
            await member.GetAsync("/api/curation/suggestions"),
            await member.PostAsJsonAsync($"/api/curation/suggestions/{id}/approve", new { catalogId = "datasets", tags = new[] { "genomics" } }),
            await member.PostAsJsonAsync($"/api/curation/suggestions/{id}/reject", new { note = "no" }),
            await member.PostAsync("/api/curation/items/samtools/hide", null),
            await member.GetAsync("/api/curation/items/hidden"),
            await member.PostAsJsonAsync("/api/curation/suggestions/not-a-guid/approve", new { }),
            await member.GetAsync("/api/curation/anything")
        })
            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await factory.CreateClient().GetAsync("/api/curation/suggestions")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The curator sees the suggestion's fields only: neither the person nor the workspace.
        var queue = await ReadAsync(await curator.GetAsync("/api/curation/suggestions"));
        var listed = queue.GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        listed.GetProperty("id").GetString().Should().Be(id);
        listed.EnumerateObject().Select(p => p.Name).Should().NotContain(["workspaceId", "submittedBy", "workspace", "submitter"]);
        (await curator.PostAsync("/api/curation/items/samtools/hide", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await member.GetAsync($"/api/workspaces/{slug}/catalogs/items/samtools")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [PostgresFact]
    public async Task SeedImport_IsIdempotent_AndSkipsAToolACuratorApprovedFirst()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = Factory(database, migrate: "skip");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
            await db.Database.MigrateAsync();
            db.CatalogItems.Add(CatalogEntry.Create("samtools-suggested", "SAMtools", "Suggested by a user.", "https://www.htslib.org", null, "MIT",
                "[]", CatalogOrigins.Suggestion, DateTimeOffset.UtcNow, [("open-source-software", ["genomics"])]));
            await db.SaveChangesAsync();
            var importer = scope.ServiceProvider.GetRequiredService<ICatalogSeedImporter>();
            (await importer.ImportAsync()).Should().Be(Seeded - 1);
            (await importer.ImportAsync()).Should().Be(0);
            (await db.CatalogItems.CountAsync()).Should().Be(Seeded);
            (await db.CatalogItems.AnyAsync(x => x.Id == "samtools")).Should().BeFalse();
            var alphafold = await db.CatalogItems.Include(x => x.Memberships).SingleAsync(x => x.Id == "alphafold-2");
            alphafold.Memberships.OrderBy(m => m.Ordinal).Select(m => m.CatalogId).Should().Equal("ml-models", "open-source-software");
            alphafold.Origin.Should().Be(CatalogOrigins.Curated);
            alphafold.TagText.Should().Contain("structure prediction");
        }
    }

    private static BiostoxApiFactory Factory(TemporaryDatabase database, string migrate = "startup") => new(new Dictionary<string, string?>
    {
        ["Database:Migrate"] = migrate,
        ["Catalogs:Curators:0"] = "user|ada"
    }, database: database);

    private static async Task<string> CatalogsAsync(HttpClient client)
    {
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        return $"/api/workspaces/{slug}/catalogs";
    }

    private static async Task<HttpStatusCode> Suggest(HttpClient client, string catalogs, int i) =>
        (await client.PostAsJsonAsync($"{catalogs}/suggestions",
            new { name = $"Tool {i}", url = $"https://tool{i}.example.org/", catalogId = "datasets", description = "x" })).StatusCode;

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
