using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Follows;
using Biostox.Application.Programs;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Follows;
using Biostox.Infrastructure.Programs;
using Biostox.Tests.Explore;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Programs;

public sealed class ProgramTests
{
    [Fact]
    public void EveryEventHasAReviewedSource_AndNamesNeverDetermineMembership()
    {
        var sources = new SeedCollection().Items.Select(i => i.Id).ToHashSet();
        foreach (var e in ProgramRegistry.All.SelectMany(p => p.Events))
            (e.Source != null || sources.Contains(e.DevelopmentId!)).Should().BeTrue();
        ProgramRegistry.StudyIds.Should().Contain("NCT03745287");
        ProgramRegistry.ForDevelopment("ctg-nct03745287").Single().Id.Should().Be("casgevy");
        ProgramRegistry.ForDevelopment("ctg-nct07901933").Single().Id.Should().Be("cajal-ctx001");
        ProgramRegistry.ForDevelopment("ctx001").Should().BeEmpty();
        ProgramRegistry.ForDevelopment("illumina-miseq-i100-2024").Single().Role.Should().Be("Supplier announcement");
        var p = ProgramRegistry.Find("casgevy")!;
        var duplicate = () => ProgramRegistry.Validate(p with { Events = [p.Events[0], p.Events[0]] });
        duplicate.Should().Throw<InvalidOperationException>();
        var badUrl = () => ProgramRegistry.Validate(p with { References = [new("Unsafe", "javascript:void(0)")] });
        badUrl.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void OrganizationLinksAreExactAndCited_AndAffiliatesRemainDistinct()
    {
        var vertex = OrganizationDirectory.Resolve("Vertex Pharmaceuticals Incorporated")!;
        OrganizationDirectory.Resolve("  VERTEX PHARMS INC. ")!.Id.Should().Be(vertex.Id);
        OrganizationDirectory.Resolve("Vertex Pharmaceuticals Clinical Center").Should().BeNull();
        OrganizationDirectory.Resolve("Merck").Should().BeNull();
        var child = OrganizationDirectory.Resolve("Allergan, Inc.")!;
        child.Relationship.Should().Be("subsidiary");
        child.SourceUrl.Should().StartWith("https://");
        child.Id.Should().NotBe(OrganizationDirectory.Resolve("AbbVie")!.Id);
        OrganizationDirectory.Resolve("Yale University")!.Id.Should().Be("ror-03v76x132");
        OrganizationDirectory.Resolve("University of California San Diego")!.Id.Should()
            .Be(OrganizationDirectory.Resolve("UNIVERSITY OF CALIFORNIA, SAN DIEGO")!.Id);
    }

    [PostgresFact]
    public async Task ProgramsAreWorkspaceScopedAndFollowedByVerifiedId()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(new Dictionary<string, string?>
        {
            ["App:PublicUrl"] = "https://biostox.example"
        }, database: database);
        var client = factory.SignedIn();
        var slug = (await client.GetFromJsonAsync<JsonElement>("/api/workspaces"))[0].GetProperty("slug").GetString();
        var path = $"/api/workspaces/{slug}";
        var programs = await client.GetFromJsonAsync<ProgramSummary[]>(path + "/programs");
        programs.Should().Contain(p => p.Id == "casgevy" && p.Organizations.Contains("CRISPR Therapeutics AG"));
        var page = await client.GetFromJsonAsync<ProgramDetail>(path + "/programs/casgevy");
        page!.Timeline.Select(e => e.Date).Should().BeInDescendingOrder();
        page.Timeline.Should().Contain(e => e.DevelopmentId == "fda-casgevy-approval-2023");
        page.Timeline.Should().Contain(e => e.OpenAlexId == "W4395068280" && e.Url == "https://doi.org/10.1056/NEJMoa2309676");
        page.Timeline.Should().NotContain(e => e.DevelopmentId == "ctg-nct07901933");
        (await client.GetAsync(path + "/programs/unknown")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.GetAsync("/api/workspaces/unknown/programs")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync(path + "/follows", new { kind = "program", targetId = "casgevy" })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(path + "/follows", new { kind = "program", targetId = "ctx001" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [PostgresFact]
    public async Task StoredStudiesAndPubMedLinksUpdateTheTimeline_AndProgramFollowsReadTheSameRecords()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: true);
        await using var db = world.Context();
        const string study = "ctg-nct07884175";
        db.StudyPublications.Add(StudyPublication.Create(study, "1234", "Test article", null, "2026", null, world.Clock.GetUtcNow()));
        await db.SaveChangesAsync();
        var page = (await new ProgramReader(db, new SeedCollection()).ReadAsync([ProgramRegistry.Find("mrna-1010")!], default)).Single();
        page.Timeline.Should().Contain(e => e.Url == "https://pubmed.ncbi.nlm.nih.gov/1234/" && e.DevelopmentId == study);
        page.Timeline.Should().Contain(e => e.DevelopmentId == study && e.Study != null);
        var follow = new FeedFollow(Guid.NewGuid(), FollowKind.Program, "mrna-1010");
        var criteria = new FeedCriteria(DateTimeOffset.UnixEpoch, [follow]);
        var feed = new FeedReader(db);
        var items = await feed.PageAsync(criteria, null, 20, default);
        items.Items.Select(i => i.Card.Id).Should().BeEquivalentTo([study, "ctg-nct07870330"]);
        items.Items.Should().OnlyContain(i => i.FollowIds.Contains(follow.Id));
    }
}
