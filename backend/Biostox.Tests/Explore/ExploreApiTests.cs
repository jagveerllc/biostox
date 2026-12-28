using Microsoft.EntityFrameworkCore;
using Jagveer.Platform.Contracts.Problems;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Follows;
using Biostox.Application.Ingestion;
using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Biostox.Infrastructure.Database;
using Biostox.Infrastructure.Ingestion;
using Biostox.Tests.Ingestion;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Jagveer.Platform.Runtime.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Biostox.Tests.Explore;

public sealed class ExploreApiTests
{
    /// <summary>A drug's page shows what its label says it is for and what expires; a search finds the approval by the label's words.</summary>
    [PostgresFact]
    public async Task AnApprovedDrug_HasItsLabelAndWhatExpires_AndASearchFindsWhatItIsFor()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var client = factory.SignedIn();
        var w = $"/api/workspaces/{(await ReadAsync(await client.GetAsync("/api/workspaces")))[0].GetProperty("slug").GetString()}/explore";
        var approvals = OpenFdaAdapter.Parse("""
            {"meta":{"results":{"total":1}},"results":[{"application_number":"NDA211675","sponsor_name":"ABBVIE INC",
              "products":[{"brand_name":"RINVOQ","active_ingredients":[{"name":"UPADACITINIB"}]}],
              "submissions":[{"submission_type":"ORIG","submission_number":"1","submission_status":"AP","submission_status_date":"20190816"}]}]}
            """, new AwardWindow(OpenFdaHistoryAdapter.From, 365 * 200, OpenFdaAdapter.DrugsPart, 0), new(2026, 11, 1), Recorded.Gazetteer).Drafts;
        await OpenFdaLabels.AddAsync(Recorded.Client(_ => Recorded.Ok("""
            {"meta":{"results":{"total":1}},"results":[{"set_id":"7a5b1d3c-0000-4000-8000-000000000001","effective_time":"20261008",
              "indications_and_usage":["1 INDICATIONS AND USAGE RINVOQ is a JAK inhibitor indicated for: ankylosing zebraitis ( 1.1 ) giant cell arteritis ( 1.2 )"],
              "openfda":{"application_number":["NDA211675"]}}]}
            """)).Client, "openfda", "https://api.fda.gov", approvals, default);
        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IDevelopmentWriter>().UpsertAsync(
                approvals.Select(d => new ClassifiedDraft(d, new RuleClassifier().Classify(ClassificationInput.From(d)).Classification)).ToList());

        var found = await ReadAsync(await client.PostAsJsonAsync($"{w}/query", new { since = "all", q = "zebraitis" }));
        found.GetProperty("items").EnumerateArray().Should().ContainSingle().Which.GetProperty("id").GetString().Should().Be("fda-nda211675-1");
        found.GetProperty("closestNames").GetArrayLength().Should().Be(0, "something matches");

        found = await ReadAsync(await client.PostAsJsonAsync($"{w}/query", new { since = "all", q = "upadacitnib" }));
        found.GetProperty("total").GetInt32().Should().Be(0);
        found.GetProperty("closestNames")[0].GetProperty("label").GetString().Should().Be("Upadacitinib");
        found = await ReadAsync(await client.PostAsJsonAsync($"{w}/query", new { since = "all", q = "zebraitis", lens = "globe" }));
        (found.GetProperty("total").GetInt32(), found.GetProperty("closestNames").GetArrayLength()).Should().Be((0, 0), "another lens has it");

        var page = await ReadAsync(await client.GetAsync($"{w}/subjects/{SubjectKey.Id(SubjectKind.Intervention, "UPADACITINIB")}"));
        var label = page.GetProperty("labels").EnumerateArray().Should().ContainSingle().Subject;
        label.GetProperty("indications").EnumerateArray().Select(l => l.GetString()).Should()
            .Equal("RINVOQ is a JAK inhibitor indicated for:", "ankylosing zebraitis", "giant cell arteritis");
        label.GetProperty("url").GetString().Should().EndWith("setid=7a5b1d3c-0000-4000-8000-000000000001");
        label.GetProperty("date").GetString().Should().Be("2026-10-08");
        label.GetProperty("products")[0].GetString().Should().Be("RINVOQ");
        label.GetProperty("approvals")[0].GetProperty("number").GetString().Should().Be("NDA 211675");
        var expiries = page.GetProperty("expiries");
        expiries.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("application").GetString()).Should().NotBeEmpty().And.OnlyContain(a => a == "NDA 211675");
        expiries.GetProperty("lists").EnumerateArray().Select(l => l.GetProperty("name").GetString()).Should().Equal("Orange Book");
        expiries.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("date").GetString()).Should().BeInAscendingOrder();
        page = await ReadAsync(await client.GetAsync($"{w}/subjects/{SubjectKey.Id(SubjectKind.Organization, "ABBVIE INC")}"));
        page.GetProperty("labels").GetArrayLength().Should().Be(0, "only a drug has labels");
    }

    /// <summary>Explore's results as CSV: the filters apply, at most 5,000 rows, as an attachment named for the workspace.</summary>
    [PostgresFact]
    public async Task Export_IsTheFilteredResultsAsCsv()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(new Dictionary<string, string?>
        {
            ["App:PublicUrl"] = "https://biostox.example"
        }, database: database);
        var client = factory.SignedIn();
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();

        var response = await client.PostAsJsonAsync($"/api/workspaces/{slug}/explore/export", new { since = "all", kinds = new[] { "ClinicalStudy" } });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        response.Content.Headers.ContentDisposition!.FileNameStar.Should().MatchRegex($"^biostox-{slug}-[0-9]{{4}}-[0-9]{{2}}-[0-9]{{2}}\\.csv$");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var bytes = await response.Content.ReadAsByteArrayAsync();
        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble(), "spreadsheets read the file as UTF-8");
        var lines = Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().StartWith("id,kind,date,title,publisher,summary,source_url,biostox_url,domains,structures,companies,first_seen_at,status,phases");
        var studies = (await ReadAsync(await client.PostAsJsonAsync($"/api/workspaces/{slug}/explore/query",
            new { since = "all", kinds = new[] { "ClinicalStudy" }, limit = 1 }))).GetProperty("total").GetInt32();
        lines.Should().HaveCount(studies + 1);
        response.Headers.GetValues("X-Biostox-Export-Rows").Single().Should().Be(studies.ToString(System.Globalization.CultureInfo.InvariantCulture));
        lines.Skip(1).Should().OnlyContain(l => l.Contains(",ClinicalStudy,"));
        lines[1].Should().Contain($"https://biostox.example/w/{slug}/d/ctg-");

        (await client.PostAsJsonAsync($"/api/workspaces/{slug}/explore/export", new { since = "all", structure = "imaginary" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync($"/api/workspaces/{slug}/explore/export", new { since = "all", limit = 10 }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "an export has no paging");

        var next = HttpStatusCode.OK;
        for (var asked = 3; asked < 20; asked++)
            next = (await client.PostAsJsonAsync($"/api/workspaces/{slug}/explore/quarter/export", new { since = "2026q3" })).StatusCode;
        next.Should().Be(HttpStatusCode.OK, "a person has 20 downloads a minute");
        foreach (var file in new[] { "export", "landscape/export", "funding/export", "quarter/export" })
            (await client.PostAsJsonAsync($"/api/workspaces/{slug}/explore/{file}", new { })).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    /// <summary>Readouts over the bundled collection: active studies soonest first, the follows filter, and bad requests.</summary>
    [PostgresFact]
    public async Task Readouts_ListActiveStudiesSoonestFirst_AndFollowingNarrowsThem()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var client = factory.SignedIn();
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        var path = $"/api/workspaces/{slug}/explore/readouts";
        // Two live studies due within 90 days: one in the heart, one not (the bundled collection's may have passed).
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Infrastructure.Intelligence.IntelligenceDbContext>();
        options.UseNpgsql(database.ConnectionString, BiostoxDatabase.Postgres<Infrastructure.Intelligence.IntelligenceDbContext>);
        await using (var db = new Infrastructure.Intelligence.IntelligenceDbContext(options.Options))
        {
            static Application.Explore.Store.DevelopmentDraft Due(string id, DateOnly date) => ExploreWorld.StudyDraft(id, $"Study {id}") with
            {
                Facts = new System.Text.Json.Nodes.JsonObject
                {
                    ["phases"] = new System.Text.Json.Nodes.JsonArray("PHASE3"), ["status"] = "RECRUITING",
                    ["primaryCompletionDate"] = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                    ["primaryCompletionDateType"] = "ESTIMATED"
                }
            };
            await new Infrastructure.Intelligence.DevelopmentWriter(db, new Infrastructure.Intelligence.IssuerDirectory(db), new TestClock(DateTimeOffset.UtcNow))
                .UpsertAsync([
                    new(Due("ctg-nct99000001", today.AddDays(60)), ExploreWorld.HeartClassification),
                    new(Due("ctg-nct99000002", today.AddDays(30)), Application.Explore.Store.DevelopmentClassification.None)
                ]);
        }

        var year = await ReadAsync(await client.PostAsJsonAsync(path, new { days = 366, limit = 100 }));
        year.GetProperty("from").GetString().Should().Be(today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        year.GetProperty("until").GetString().Should().Be(today.AddDays(366).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        year.GetProperty("following").GetBoolean().Should().BeFalse();
        var studies = year.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("study")).ToList();
        studies.Should().OnlyContain(s => s.GetProperty("statusGroup").GetString() == "active");
        var due = studies.Select(s => s.GetProperty("primaryCompletionDate").GetString() ?? s.GetProperty("completionDate").GetString()!).ToList();
        due.Should().BeInAscendingOrder(StringComparer.Ordinal);
        var ids = studies.Select(s => s.GetProperty("id").GetString()).ToList();
        ids.Should().Contain(["ctg-nct99000001", "ctg-nct99000002"]);
        ids.IndexOf("ctg-nct99000002").Should().BeLessThan(ids.IndexOf("ctg-nct99000001"), "soonest first");

        var nothingFollowed = await ReadAsync(await client.PostAsJsonAsync(path, new { following = true }));
        nothingFollowed.GetProperty("followCount").GetInt32().Should().Be(0);
        nothingFollowed.GetProperty("items").GetArrayLength().Should().Be(0);

        (await client.PostAsJsonAsync($"/api/workspaces/{slug}/follows", new { kind = "structure", targetId = "heart" })).EnsureSuccessStatusCode();
        var followed = await ReadAsync(await client.PostAsJsonAsync(path, new { following = true, days = 366, limit = 100 }));
        followed.GetProperty("followCount").GetInt32().Should().Be(1);
        followed.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("study").GetProperty("id").GetString())
            .Should().Contain("ctg-nct99000001").And.NotContain("ctg-nct99000002");
        followed.GetProperty("items").EnumerateArray().Should().OnlyContain(i =>
            i.GetProperty("following").EnumerateArray().Select(f => f.GetString()).SequenceEqual(new[] { "Heart" }));
        // Watching the other study brings it in, labelled as watched rather than by its title.
        (await client.PostAsJsonAsync($"/api/workspaces/{slug}/follows", new { kind = "development", targetId = "ctg-nct99000002" }))
            .EnsureSuccessStatusCode();
        var watched = await ReadAsync(await client.PostAsJsonAsync(path, new { following = true, days = 366, limit = 100 }));
        watched.GetProperty("followCount").GetInt32().Should().Be(2);
        watched.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("study").GetProperty("id").GetString() == "ctg-nct99000002")
            .GetProperty("following").EnumerateArray().Select(f => f.GetString()).Should().Equal("Watching");
        var heart = await ReadAsync(await client.PostAsJsonAsync(path, new { structure = "heart", days = 366, limit = 100 }));
        heart.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("study").GetProperty("id").GetString())
            .Should().Equal(followed.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("study").GetProperty("id").GetString()));

        var overdue = await ReadAsync(await client.PostAsJsonAsync(path, new { list = "Overdue", days = 366 }));
        overdue.GetProperty("until").GetString().Should().Be(year.GetProperty("from").GetString(), "the other lists look back from today");
        overdue.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("study").GetProperty("id").GetString()).Should().NotIntersectWith(ids);

        foreach (var bad in new object[] { new { days = 0 }, new { days = 367 }, new { cursor = "no" }, new { structure = "imaginary" }, new { list = "Someday" } })
            (await client.PostAsJsonAsync(path, bad)).StatusCode.Should().Be(HttpStatusCode.BadRequest, JsonSerializer.Serialize(bad));
        (await client.PostAsJsonAsync($"/api/workspaces/nobodys/explore/readouts", new { })).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>Every Explore route on a freshly migrated and seeded database, as the local user.</summary>
    [PostgresFact]
    public async Task Routes_AnswerFromTheStore_WithCacheHeadersAndWorkspaceChecks()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var client = factory.SignedIn();
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        var w = $"/api/workspaces/{slug}/explore";

        var response = await client.PostAsJsonAsync($"{w}/query", new { since = "all", limit = 10 });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var first = await response.Content.ReadFromJsonAsync<JsonElement>();
        first.GetProperty("total").GetInt32().Should().Be(437);
        first.GetProperty("items").GetArrayLength().Should().Be(10);
        var card = first.GetProperty("items")[0];
        card.GetProperty("kind").ValueKind.Should().Be(JsonValueKind.String);
        card.GetProperty("date").GetString().Should().MatchRegex("^[0-9]{4}-[0-9]{2}-[0-9]{2}$");
        first.GetProperty("facets").GetProperty("lenses").GetProperty("network").GetInt32().Should().Be(437);
        first.GetProperty("facets").GetProperty("structures").GetProperty("lab-sequencing").GetInt32().Should().BeGreaterThan(0);
        first.GetProperty("freshness").GetProperty("sources").GetInt32().Should().Be(10, "the seven APIs, two feeds and PubMed are on by default");
        first.GetProperty("freshness").GetProperty("updatedAt").ValueKind.Should().Be(JsonValueKind.Null);

        var cursor = first.GetProperty("nextCursor").GetString();
        var second = await ReadAsync(await client.PostAsJsonAsync($"{w}/query", new { since = "all", limit = 10, cursor }));
        second.GetProperty("total").GetInt32().Should().Be(437);
        second.GetProperty("facets").ValueKind.Should().Be(JsonValueKind.Null);
        second.GetProperty("items")[0].GetProperty("id").GetString().Should().NotBe(card.GetProperty("id").GetString());

        var subjects = await ReadAsync(await client.PostAsJsonAsync($"{w}/subjects", new { since = "all", search = "astra", kind = "Organization" }));
        subjects.GetProperty("items").EnumerateArray().Should().Contain(s => s.GetProperty("label").GetString() == "AstraZeneca");
        subjects.GetProperty("kindCounts").GetProperty("Organization").GetInt32().Should().BeGreaterThan(0);

        var astra = subjects.GetProperty("items").EnumerateArray().Single(s => s.GetProperty("label").GetString() == "AstraZeneca");
        var page = await ReadAsync(await client.GetAsync($"{w}/subjects/{astra.GetProperty("id").GetString()}"));
        page.GetProperty("label").GetString().Should().Be("AstraZeneca");
        page.GetProperty("symbol").GetString().Should().Be("AZN");
        page.GetProperty("count").GetInt32().Should().Be(astra.GetProperty("count").GetInt32());
        page.GetProperty("kinds").EnumerateObject().Sum(k => k.Value.GetInt32()).Should().Be(astra.GetProperty("count").GetInt32());
        foreach (var unknown in new[] { "organization-0000000000000000", "nobody" })
            (await client.GetAsync($"{w}/subjects/{unknown}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var landscape = await ReadAsync(await client.PostAsJsonAsync($"{w}/landscape", new { subject = astra.GetProperty("id").GetString(), rows = "Intervention" }));
        landscape.GetProperty("studies").GetInt32().Should().Be(page.GetProperty("kinds").GetProperty("ClinicalStudy").GetInt32());
        landscape.GetProperty("rows")[0].GetProperty("phases").EnumerateObject().Select(p => p.Name).Should().Equal("Phase1", "Phase2", "Phase3", "Phase4");
        (await client.PostAsJsonAsync($"{w}/landscape", new { rows = "Technology" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var treatment = landscape.GetProperty("rows")[0];
        var both = await ReadAsync(await client.PostAsJsonAsync($"{w}/query",
            new { subject = astra.GetProperty("id").GetString(), with = treatment.GetProperty("id").GetString(), kinds = new[] { "ClinicalStudy" } }));
        both.GetProperty("total").GetInt32().Should().Be(treatment.GetProperty("studies").GetInt32());
        both.GetProperty("subjectLabel").GetString().Should().Be("AstraZeneca");
        both.GetProperty("withLabel").GetString().Should().Be(treatment.GetProperty("label").GetString());

        var file = await client.PostAsJsonAsync($"{w}/landscape/export", new { subject = astra.GetProperty("id").GetString(), rows = "Intervention" });
        file.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var lines = (await file.Content.ReadAsStringAsync()).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("id,name,kind,studies,phase_1,phase_2,phase_3,phase_4,no_phase,biostox_url");
        lines.Should().HaveCount(landscape.GetProperty("total").GetInt32() + 1);
        lines[1].Should().StartWith(treatment.GetProperty("id").GetString()).And.EndWith($"/s/{treatment.GetProperty("id").GetString()}");

        var funding = await ReadAsync(await client.PostAsJsonAsync($"{w}/funding", new { since = "all", sort = "Nih", limit = 1 }));
        funding.GetProperty("awards").GetInt32().Should().Be(funding.GetProperty("nih").GetProperty("awards").GetInt32() + funding.GetProperty("nsf").GetProperty("awards").GetInt32());
        var funded = funding.GetProperty("rows").EnumerateArray().Should().ContainSingle().Subject;
        (await client.PostAsJsonAsync($"{w}/funding", new { limit = 201 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        lines = (await (await client.PostAsJsonAsync($"{w}/funding/export", new { since = "all", sort = "Nih" })).Content.ReadAsStringAsync())
            .TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("id,organization,place,awards,nih_awards,nih_awarded_usd,nsf_awards,nsf_estimated_usd,latest_award,biostox_url");
        lines.Should().HaveCount(funding.GetProperty("total").GetInt32() + 1);
        lines[1].Should().StartWith(funded.GetProperty("id").GetString());

        var quarter = await ReadAsync(await client.PostAsJsonAsync($"{w}/quarter", new { since = "2026q3" }));
        quarter.GetProperty("label").GetString().Should().Be("Q3 2026");
        var posted = quarter.GetProperty("counts")[0];
        posted.GetProperty("id").GetString().Should().Be("ClinicalStudy");
        var inQuarter = await ReadAsync(await client.PostAsJsonAsync($"{w}/query", new { since = "2026q3", kinds = new[] { "ClinicalStudy" } }));
        posted.GetProperty("now").GetInt32().Should().Be(inQuarter.GetProperty("total").GetInt32()).And.BeGreaterThan(0);
        foreach (var since in new[] { "90d", "2126q1" })
            (await client.PostAsJsonAsync($"{w}/quarter", new { since })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        lines = (await (await client.PostAsJsonAsync($"{w}/quarter/export", new { since = "2026q3" })).Content.ReadAsStringAsync())
            .TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("quarter,what,date,title,organization,phases,why_stopped,id,biostox_url");
        lines.Should().HaveCount(quarter.GetProperty("lists").EnumerateArray().Sum(l => l.GetProperty("total").GetInt32()) + 1);

        var houston = (await ReadAsync(await client.GetAsync($"{w}/nearby/places?q=houston, TX")))[0];
        houston.GetProperty("label").GetString().Should().Be("Houston, Texas, United States");
        var place = houston.GetProperty("key").GetString();
        var near = await ReadAsync(await client.PostAsJsonAsync($"{w}/nearby", new { place, within = 25, study = new[] { "Completed" }, since = "30d" }));
        near.GetProperty("place").GetProperty("label").GetString().Should().Be("Houston, Texas, United States");
        near.GetProperty("total").GetInt32().Should().Be(near.GetProperty("items").GetArrayLength()).And.BePositive("only the place and the topic narrow it");
        near.GetProperty("items")[0].GetProperty("kilometers").GetInt32().Should().Be(0);
        foreach (var refused in new object[] { new { within = 25 }, new { place, within = 0 }, new { place = "1.0000,1.0000" } })
            (await client.PostAsJsonAsync($"{w}/nearby", refused)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var places = await ReadAsync(await client.PostAsJsonAsync($"{w}/places", new { since = "all" }));
        places.GetProperty("located").GetInt32().Should().Be(357);
        var cell = places.GetProperty("cells")[0].GetProperty("key").GetString();
        var inCell = await ReadAsync(await client.GetAsync($"{w}/places/{cell}?since=all"));
        inCell.GetArrayLength().Should().BeGreaterThan(0);
        (await client.GetAsync($"{w}/places/not-a-cell")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var item = await ReadAsync(await client.GetAsync($"{w}/developments/ctg-nct07911553"));
        item.GetProperty("qualifier").GetString().Should().Contain("registration");
        item.GetProperty("companies")[0].GetProperty("symbol").GetString().Should().Be("AZN");
        item.GetProperty("facts").GetProperty("nctId").GetString().Should().Be("NCT07911553");
        (await client.GetAsync($"{w}/developments/ctg-unknown")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync($"{w}/developments/..%2Fsecret")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var taxonomy = await client.GetAsync($"{w}/taxonomy");
        taxonomy.Headers.CacheControl!.Private.Should().BeTrue();
        taxonomy.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromMinutes(5));
        var view = await taxonomy.Content.ReadFromJsonAsync<JsonElement>();
        view.GetProperty("revision").GetInt32().Should().Be(ExploreTaxonomy.ClassificationRevision);
        view.GetProperty("structures").GetArrayLength().Should().Be(39);
        view.GetProperty("structures")[0].TryGetProperty("parentId", out _).Should().BeTrue();
        view.GetProperty("domains").GetArrayLength().Should().Be(8);

        var sources = await ReadAsync(await client.GetAsync($"{w}/sources"));
        sources.EnumerateArray().Select(s => s.GetProperty("key").GetString())
            .Should().Equal("ctgov", "nih", "nsf", "openfda", "biorxiv", "medrxiv", "sec", "fda-meetings", "feed:fda-press-releases", "feed:nsf-news", "pubmed",
                "biotools", "curated");
        sources.EnumerateArray().Where(s => s.GetProperty("enabled").GetBoolean()).Select(s => s.GetProperty("key").GetString())
            .Should().NotContain("sec", "SEC filings stay off until the operator names itself").And.HaveCount(12);
        sources.EnumerateArray().Single(s => s.GetProperty("key").GetString() == "feed:nsf-news").GetProperty("lastSuccessAt").ValueKind
            .Should().Be(JsonValueKind.Null, "the api role doesn't ingest");
        sources.EnumerateArray().Single(s => s.GetProperty("key").GetString() == "curated").GetProperty("itemCount").GetInt32().Should().Be(437);

        foreach (var other in new[]
                 {
                     await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/query", new { }),
                     await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/subjects", new { }),
                     await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/landscape", new { }),
                     await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/landscape/export", new { }),
                     await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/funding", new { }),
                     await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/funding/export", new { }),
                     await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/quarter", new { }),
                     await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/quarter/export", new { }),
                     await client.GetAsync($"/api/workspaces/someone-else/explore/subjects/{astra.GetProperty("id").GetString()}"),
                     await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/nearby", new { place }),
                     await client.GetAsync("/api/workspaces/someone-else/explore/nearby/places?q=boston"),
                     await client.PostAsJsonAsync("/api/workspaces/someone-else/explore/places", new { }),
                     await client.GetAsync($"/api/workspaces/someone-else/explore/places/{cell}"),
                     await client.GetAsync("/api/workspaces/someone-else/explore/developments/ctg-nct07911553"),
                     await client.GetAsync("/api/workspaces/someone-else/explore/taxonomy"),
                     await client.GetAsync("/api/workspaces/someone-else/explore/sources")
                 })
            other.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    /// <summary>
    /// S2 F8: the drawer lists bio.tools as a Catalogs source, counts the whole bundled collection and none of it as
    /// new, and gives a failing source's message without its code (which comes separately).
    /// </summary>
    [PostgresFact]
    public async Task Sources_ListBioToolsAsACatalogsSource_CountTheBundledCollection_AndSplitTheError()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(new Dictionary<string, string?>
        {
            ["App:Role"] = "api"
        }, database: database);
        var client = factory.SignedIn();
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        await database.ExecuteAsync(
            """
            INSERT INTO "SourceStates" ("Key", "NextRunAt", "LastAttemptAt", "LastError", "ItemCount")
            VALUES ('feed:fda-press-releases', now(), now(), 'http-503: FDA press releases answered HTTP 503.', 0)
            """);

        var sources = (await client.GetFromJsonAsync<JsonElement>($"/api/workspaces/{slug}/explore/sources")).EnumerateArray()
            .ToDictionary(s => s.GetProperty("key").GetString()!);

        sources["curated"].GetProperty("itemCount").GetInt32().Should().Be(437);
        sources["curated"].GetProperty("newLast24h").GetInt32().Should().Be(0, "the bundled collection was imported, not published, today");
        sources["ctgov"].GetProperty("newLast24h").GetInt32().Should().Be(0, "ClinicalTrials.gov's bundled records aren't its news either");
        sources["biotools"].GetProperty("area").GetString().Should().Be("catalogs");
        sources["biotools"].GetProperty("label").GetString().Should().Be("bio.tools");
        sources.Values.Where(s => s.GetProperty("key").GetString() != "biotools")
            .Should().OnlyContain(s => s.GetProperty("area").GetString() == "explore");
        var failing = sources["feed:fda-press-releases"];
        failing.GetProperty("lastError").GetString().Should().Be("FDA press releases answered HTTP 503.");
        failing.GetProperty("code").GetString().Should().Be("http-503");
        sources["ctgov"].GetProperty("code").ValueKind.Should().Be(JsonValueKind.Null);

        var freshness = (await (await client.PostAsJsonAsync($"/api/workspaces/{slug}/explore/query", new { })).Content
            .ReadFromJsonAsync<JsonElement>()).GetProperty("freshness");
        freshness.GetProperty("sources").GetInt32().Should().Be(10, "the seven APIs, two feeds and PubMed; bio.tools feeds Catalogs");
        freshness.GetProperty("failing").GetInt32().Should().Be(1);
    }

    [PostgresFact]
    public async Task UnknownFilterValues_AreExploreFilterProblems()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var client = factory.SignedIn();
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();

        foreach (var (body, filter) in new[]
                 {
                     ("{\"structure\":\"imaginary\"}", "structure"),
                     ("{\"domains\":[\"unrecognized\"]}", "domains"),
                     ("{\"since\":\"2w\"}", "since"),
                     ("{\"subject\":\"organization-0000000000000000\"}", "subject"),
                     ("{\"place\":\"1.0000,1.0000\"}", "place"),
                     ("{\"cursor\":\"bm90LWEtY3Vyc29y\"}", "cursor")
                 })
        {
            var response = await client.PostAsync($"/api/workspaces/{slug}/explore/query", new StringContent(body, Encoding.UTF8, "application/json"));
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, body);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            problem.GetProperty("type").GetString().Should().Be("explore-filter");
            problem.GetProperty("filter").GetString().Should().Be(filter);
        }
    }

    /// <summary>
    /// Wave-2 review F5: a NUL (which PostgreSQL refuses in text) in <c>q</c>, a subjects search or a forged cursor's
    /// id answered 500. They are filter problems; nothing else that takes text answers 500 either.
    /// </summary>
    [PostgresFact]
    public async Task ControlCharactersAndForgedCursors_AreExploreFilterProblems()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var client = factory.SignedIn();
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        var w = $"/api/workspaces/{slug}";
        static string Cursor(string id) => new ExploreCursor(new DateOnly(2026, 1, 1), id, 5, 0).Encode();

        foreach (var (path, body, filter) in new[]
                 {
                     ("explore/query", "{\"since\":\"all\",\"q\":\"gene\\u0000therapy\"}", "q"),
                     ("explore/query", "{\"since\":\"all\",\"q\":\"gene\\u0001therapy\"}", "q"),
                     ("explore/places", "{\"q\":\"x\\u0000\"}", "q"),
                     ("explore/subjects", "{\"since\":\"all\",\"search\":\"astra\\u0000\"}", "search"),
                     ("explore/query", $"{{\"since\":\"all\",\"cursor\":\"{Cursor("ctg-\0x")}\"}}", "cursor"),
                     ("explore/query", $"{{\"since\":\"all\",\"cursor\":\"{Cursor("CTG X")}\"}}", "cursor"),
                     ("views", "{\"name\":\"Mine\",\"query\":{\"q\":\"a\\u0000\"}}", "q")
                 })
        {
            var response = await client.PostAsync($"{w}/{path}", new StringContent(body, Encoding.UTF8, "application/json"));
            var text = await response.Content.ReadAsStringAsync();
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, body + " " + text);
            var problem = JsonDocument.Parse(text).RootElement;
            problem.GetProperty("type").GetString().Should().Be("explore-filter", body);
            problem.GetProperty("filter").GetString().Should().Be(filter, body);
        }

        var newCursor = new NewCursor(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "ctg-\0x", 5).Encode();
        var forged = await client.GetAsync($"{w}/new?cursor={newCursor}");
        forged.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await forged.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString().Should().Be("explore-filter");

        foreach (var (path, body) in new[]
                 {
                     ("explore/query", "{\"q\":\"\\ud800\"}"),
                     ("follows", "{\"kind\":\"subject\",\"targetId\":\"organization-\\u0000\"}"),
                     ("follows", "{\"kind\":\"company\",\"targetId\":\"MRNA\\u0000\"}"),
                     ("follows", "{\"kind\":\"structure\",\"targetId\":\"heart\\u0000\"}"),
                     ("views", "{\"name\":\"Mi\\u0000ne\"}")
                 })
        {
            var response = await client.PostAsync($"{w}/{path}", new StringContent(body, Encoding.UTF8, "application/json"));
            ((int)response.StatusCode).Should().BeInRange(400, 499, body + " " + await response.Content.ReadAsStringAsync());
        }
        var places = await client.GetAsync($"{w}/explore/places/1.0,1.0?q=%00");
        ((int)places.StatusCode).Should().Be(400, await places.Content.ReadAsStringAsync());
    }

    /// <summary>S2 F15: a body that doesn't bind is an <c>invalid-request</c> problem naming the member, not an empty 400.</summary>
    [Theory]
    [InlineData("explore/query", "{\"lenses\":[]}", "lenses", "'lenses' isn't valid")]
    [InlineData("explore/subjects", "{\"structureId\":\"brain\"}", "structureId", "'structureId' isn't valid")]
    [InlineData("explore/places", "{\"zoom\":3}", "zoom", "'zoom' isn't valid")]
    [InlineData("explore/query", "{\"limit\":\"many\"}", "limit", "'limit' isn't valid")]
    [InlineData("explore/query", "{\"since\":", null, "isn't valid JSON")]
    [InlineData("explore/subjects", "{,}", null, "isn't valid JSON")]
    public async Task UnbindableBodies_AreInvalidRequestProblems(string path, string body, string? member, string detail)
    {
        await using var factory = new BiostoxApiFactory();
        using var client = factory.SignedIn();
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();

        var response = await client.PostAsync($"/api/workspaces/{slug}/{path}", new StringContent(body, Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("type").GetString().Should().Be("invalid-request");
        problem.GetProperty("detail").GetString().Should().Contain(detail).And.NotContain("Biostox.").And.NotContain("System.");
        if (member is null)
            problem.TryGetProperty("member", out _).Should().BeFalse();
        else
            problem.GetProperty("member").GetString().Should().Be(member);
    }

    [Theory]
    [InlineData("{\"structureId\":\"brain\"}")]
    [InlineData("{\"limit\":101}")]
    [InlineData("{\"limit\":0}")]
    [InlineData("{\"company\":\"../private\"}")]
    [InlineData("{\"place\":\"Boston\"}")]
    [InlineData("{\"subject\":\"AstraZeneca\"}")]
    public async Task MalformedRequests_AreRejectedBeforeTheStore(string body)
    {
        await using var factory = new BiostoxApiFactory();
        using var client = factory.SignedIn();
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        var response = await client.PostAsync($"/api/workspaces/{slug}/explore/query", new StringContent(body, Encoding.UTF8, "application/json"));
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Handlers_CheckTheWorkspaceBeforeTouchingTheStore()
    {
        var reader = new Mock<IExploreReader>(MockBehavior.Strict);
        var clock = new TestClock(DateTimeOffset.UtcNow);
        var access = new WorkspaceAccess(new InMemoryPeople(), null!, clock);
        var freshness = new ExploreFreshnessReader(new BundledSourceRegistry(), reader.Object);

        await FluentActions.Awaiting(() => new QueryExploreHandler(access, reader.Object, Mock.Of<IFollowStore>(MockBehavior.Strict), freshness, clock)
            .Handle(new("other", "team", new ExploreFilters(Structure: "imaginary")), default)).Should().ThrowAsync<RuleException>();
        await FluentActions.Awaiting(() => new QuerySubjectsHandler(access, reader.Object, clock)
            .Handle(new("other", "team", new ExploreFilters()), default)).Should().ThrowAsync<RuleException>();
        await FluentActions.Awaiting(() => new QueryPlacesHandler(access, reader.Object, clock)
            .Handle(new("other", "team", new ExploreFilters()), default)).Should().ThrowAsync<RuleException>();
        await FluentActions.Awaiting(() => new GetPlaceCellHandler(access, reader.Object, clock)
            .Handle(new("other", "team", "42.4,-71.1", new ExploreFilters()), default)).Should().ThrowAsync<RuleException>();
        await FluentActions.Awaiting(() => new GetDevelopmentHandler(access, reader.Object)
            .Handle(new("other", "team", "ctg-nct07911553"), default)).Should().ThrowAsync<RuleException>();
        await FluentActions.Awaiting(() => new GetExploreTaxonomyHandler(access)
            .Handle(new("other", "team"), default)).Should().ThrowAsync<RuleException>();
        await FluentActions.Awaiting(() => new ExportExploreHandler(access, reader.Object, new AppInstance("biostox", TestAccounts.PublicUrl), clock)
            .Handle(new("other", "team", new ExploreFilters()), default)).Should().ThrowAsync<RuleException>();
        await FluentActions.Awaiting(() => new GetReadoutsHandler(access, reader.Object, Mock.Of<Application.Follows.IFollowStore>(MockBehavior.Strict),
                Mock.Of<Application.Follows.IFeedReader>(MockBehavior.Strict), clock)
            .Handle(new("other", "team", new ExploreFilters(), Following: true), default)).Should().ThrowAsync<RuleException>();
        await FluentActions.Awaiting(() => new GetExploreSourcesHandler(access, new BundledSourceRegistry(), reader.Object, ExploreWorld.Seed.Value, clock)
            .Handle(new("other", "team"), default)).Should().ThrowAsync<RuleException>();
        reader.VerifyNoOtherCalls();
    }

    /// <summary>For a person who accepted analytics on the installation's website: a search, not a page that opens or goes on.</summary>
    [PostgresFact]
    public async Task ASearch_IsCounted_AndWhatAPageAsksForIsNot()
    {
        const string stream = "G-ABC1234567";
        var google = new FakeHttpMessageHandler(_ => new(HttpStatusCode.NoContent));
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(new()
        {
            ["Analytics:Enabled"] = "true", ["Analytics:Website"] = "https://example.com", ["Analytics:MeasurementId"] = stream, ["Analytics:ApiSecret"] = "a_secret-of-the-stream"
        }, services => services.AddHttpClient("analytics").ConfigurePrimaryHttpMessageHandler(() => google), database);
        using var client = factory.SignedIn();
        client.BaseAddress = new Uri(TestAccounts.PublicUrl);
        client.DefaultRequestHeaders.Add("Sec-Fetch-Site", "same-origin");
        var end = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds();
        client.DefaultRequestHeaders.Add("Cookie", $"__Host-jv-consent=v1.yes.{end}; __Host-jv-ga=v1.{stream}.1234.5678.999.{end}");

        await ReadAsync(await client.GetAsync("/api/workspaces"));
        await ReadAsync(await client.PostAsJsonAsync("/api/workspaces/ada/explore/query", new { }));
        await ReadAsync(await client.PostAsJsonAsync("/api/workspaces/ada/explore/query", new { q = "gene therapy", limit = 5 }));
        await ReadAsync(await client.PostAsJsonAsync("/api/workspaces/ada/explore/query", new { q = "gene therapy" }));

        for (var i = 0; i < 200 && google.RequestBodies.Count == 0; i++) await Task.Delay(10);
        await Task.Delay(100);
        google.RequestBodies.Should().ContainSingle().Which.Should().Contain("research_used").And.NotContain("gene");
    }

    [Fact]
    public async Task AWorkspaceWhosePlanLeavesBiostoxOut_OpensNothing()
    {
        await using var factory = new BiostoxApiFactory();
        using var client = factory.SignedIn("Ada", ClaimWorkspace.Team() with { Product = "another" });

        (await client.GetAsync("/api/workspaces/ada/explore/taxonomy")).StatusCode.Should().Be(HttpStatusCode.OK);
        var refused = await client.GetAsync("/api/workspaces/acme/explore/taxonomy");

        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString().Should().Be("product-not-included");
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
