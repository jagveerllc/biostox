using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>The studies that recruit within some distance of a place, and the places a name can mean.</summary>
public sealed class NearbyTrialsTests
{
    private static readonly DraftPlace Boston = Site("Boston, Massachusetts, United States", 42.36005, -71.05895);
    private static readonly DraftPlace Cambridge = Site("Cambridge, Massachusetts, United States", 42.3751, -71.10561);
    private static readonly DraftPlace Providence = Site("Providence, Rhode Island, United States", 41.82399, -71.41283);
    private static readonly DraftPlace CambridgeUk = Site("Cambridge, United Kingdom", 52.2, 0.11667);

    [PostgresFact]
    public async Task Trials_AreThoseThatRecruitWithinTheDistance_TheNearestFirst()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world,
            Study(1, "RECRUITING", Providence with { Recruiting = true }, Cambridge with { Recruiting = true }),
            Study(2, "RECRUITING", Boston with { Recruiting = false }, Providence),
            Study(3, "RECRUITING", CambridgeUk),
            Study(4, "RECRUITING", Boston),
            Study(5, "COMPLETED", Boston),
            Study(6, "ENROLLING_BY_INVITATION", Boston),
            Study(7, "NOT_YET_RECRUITING", Boston));
        await using var db = world.Context();
        var nearby = new NearbyReader(db);
        async Task<(int Total, IReadOnlyList<NearbyTrial> Items)> FindAsync(int within, int take = 25, string? q = null) => await nearby.TrialsAsync(
            await world.CriteriaAsync(db, new ExploreFilters(Kinds: ["ClinicalStudy"], Study: [StudyFilters.Recruiting], Q: q)), Boston.Latitude, Boston.Longitude, within, take, default);

        var close = await FindAsync(10);
        close.Items.Select(t => (t.Id, t.Nearest, t.Kilometers, t.Places)).Should().Equal(
            ("ctg-nct4", Boston.Label, 0, 1), ("ctg-nct1", Cambridge.Label, 4, 1));
        close.Items[0].Should().BeEquivalentTo(new { Phases = new[] { "Phase2" }, Sponsor = "AbbVie", Sex = "FEMALE", MinimumAge = "18 Years",
            MaximumAge = (string?)null, HealthyVolunteers = false, Updated = "2026-11-02" }, o => o.ExcludingMissingMembers());

        var far = await FindAsync(100, take: 2);
        far.Total.Should().Be(3);
        far.Items.Select(t => t.Id).Should().Equal("ctg-nct4", "ctg-nct1");
        (await FindAsync(100)).Items[^1].Should().BeEquivalentTo(new { Id = "ctg-nct2", Nearest = Providence.Label, Kilometers = 66, Places = 1 }, o => o.ExcludingMissingMembers(),
            "its location in Boston isn't recruiting");
        (await FindAsync(100, q: "nothing")).Total.Should().Be(0);

        // The location in Boston closes: the registry's next update takes the study off the list.
        await WriteAsync(world, Study(4, "RECRUITING", Boston with { Recruiting = false }));
        (await FindAsync(10)).Items.Select(t => t.Id).Should().Equal("ctg-nct1");
    }

    [PostgresFact]
    public async Task APlace_IsFoundByHowItsNameBegins()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world, Study(1, "RECRUITING", CambridgeUk, Cambridge), Study(2, "RECRUITING", Cambridge), Study(3, "RECRUITING", Site("Montreal, Quebec, Canada", 45.50884, -73.58781)),
            Study(4, "RECRUITING", Boston with { Role = "Awardee" }));
        await using var db = world.Context();
        var nearby = new NearbyReader(db);
        async Task<IEnumerable<string>> FindAsync(string text) => (await nearby.PlacesAsync(text, 8, default)).Select(p => p.Label);

        (await FindAsync("cambridge")).Should().Equal(Cambridge.Label, CambridgeUk.Label);
        (await FindAsync("Cambridge, U")).Should().Equal(CambridgeUk.Label);
        (await FindAsync("Montréal")).Should().Equal("Montreal, Quebec, Canada");
        (await FindAsync("%")).Should().BeEmpty();
        (await FindAsync("Boston")).Should().BeEmpty("no study runs there");
        (await nearby.PlacesAsync("cambridge", 1, default)).Should().Equal(new StudyPlace("42.3751,-71.1056", Cambridge.Label));
        (await nearby.LabelAsync("52.2000,0.1167", default)).Should().Be(CambridgeUk.Label);
        (await nearby.LabelAsync("1.0000,2.0000", default)).Should().Be("1.0000,2.0000", "no study runs there any more");
    }

    private static DraftPlace Site(string label, double latitude, double longitude) =>
        new(label, latitude, longitude, DevelopmentPlace.StudyLocation, "Site", "locations[0]", "exact");

    private static DevelopmentDraft Study(int number, string status, params DraftPlace[] places) => ExploreWorld.StudyDraft($"ctg-nct{number}") with
    {
        Places = places,
        Facts = new JsonObject
        {
            [DevelopmentFacts.Phases] = new JsonArray("PHASE2"), [DevelopmentFacts.Status] = status, [DevelopmentFacts.Sponsor] = "AbbVie",
            [DevelopmentFacts.Sex] = "FEMALE", [DevelopmentFacts.MinimumAge] = "18 Years", [DevelopmentFacts.HealthyVolunteers] = false,
            [DevelopmentFacts.LastUpdatedDate] = "2026-11-02"
        }
    };

    private static async Task WriteAsync(ExploreWorld world, params DevelopmentDraft[] drafts)
    {
        await using var db = world.Context();
        await world.Writer(db).UpsertAsync(drafts.Select(d => new ClassifiedDraft(d, DevelopmentClassification.None with { Study = StudyFilters.Of(d.Facts) })).ToList());
    }
}
