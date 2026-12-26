using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Follows;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Follows;
using Biostox.Infrastructure.Intelligence;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Biostox.Tests.Explore;

/// <summary>Records that write one drug or condition in different ways, joined in the store. Needs <c>BIOSTOX_TEST_POSTGRES</c>.</summary>
public sealed class SubjectNameStoreTests
{
    private static readonly string Pembrolizumab = SubjectKey.Id(SubjectKind.Intervention, "Pembrolizumab");
    private static readonly string LungCancer = SubjectKey.Id(SubjectKind.Condition, "Non-Small Cell Lung Cancer");

    [PostgresFact]
    public async Task OneDrugUnderManyNames_IsOneSubject_HoweverItIsAskedFor()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world, Study("ctg-nct90000001", "First-line treatment", "MK-3475", "NSCLC"),
            Study("ctg-nct90000002", "Second-line treatment", "Pembrolizumab 200 mg", "Carcinoma, Non-Small-Cell Lung"),
            Study("ctg-nct90000003", "Placebo-controlled treatment", "Placebo to Pembrolizumab", "Lung Cancer"));
        (await JoinAsync(world)).Links.Should().BeGreaterThan(0);
        (await JoinAsync(world)).Should().Be(new SubjectJoinResult(0, 0, 0), "nothing changed since");
        // Written after the names are known: joined at once.
        await WriteAsync(world, Study("ctg-nct90000004", "Third-line treatment", "Keytruda", "Non-small Cell Lung Cancer (NSCLC)"));

        await using var db = world.Context();
        var reader = ExploreWorld.Reader(db);
        var listed = await reader.SubjectsAsync(ExploreCriteria.All, "keytruda", null, 0, 10, default);
        listed.Items.Should().ContainSingle().Which.Should().Match<ExploreSubjectCount>(s => s.Id == Pembrolizumab && s.Label == "Pembrolizumab" && s.Count == 3);
        listed.Items[0].AlsoCalled.Should().StartWith("Keytruda", "it was searched for").And.Contain("MK-3475").And.HaveCount(4);
        (await reader.SubjectsAsync(ExploreCriteria.All, "nsclc", null, 0, 10, default)).Items.Should().ContainSingle().Which.Count.Should().Be(3);

        // By the subject, by the id of another name (an old link), and by any name in the text.
        foreach (var filters in new[]
                 {
                     new ExploreFilters(Subject: Pembrolizumab), new ExploreFilters(Subject: SubjectKey.Id(SubjectKind.Intervention, "MK-3475")),
                     new ExploreFilters(Q: "lambrolizumab nsclc")
                 })
        {
            var criteria = await world.CriteriaAsync(db, filters);
            (await reader.PageAsync(criteria, false, null, 10, default)).Items.Select(i => i.Id)
                .Should().BeEquivalentTo(["ctg-nct90000001", "ctg-nct90000002", "ctg-nct90000004"], $"{filters}");
        }
        (await reader.PageAsync(await world.CriteriaAsync(db, new(Q: "\"keytruda\"")), true, null, 10, default)).Items
            .Should().ContainSingle("quotes ask for the word itself").Which.Id.Should().Be("ctg-nct90000004");

        // The record keeps its own words.
        (await reader.DevelopmentAsync("ctg-nct90000001", default))!.Subjects.Should().BeEquivalentTo([
            new DevelopmentSubjectView(SubjectKey.Id(SubjectKind.Organization, "AbbVie"), "AbbVie", SubjectKind.Organization, "Lead sponsor"),
            new DevelopmentSubjectView(Pembrolizumab, "MK-3475", SubjectKind.Intervention, "Drug", "Pembrolizumab"),
            new DevelopmentSubjectView(LungCancer, "NSCLC", SubjectKind.Condition, "Condition", "Non-Small Cell Lung Cancer")
        ]);
    }

    [PostgresFact]
    public async Task Follows_MoveToTheSubjectTheirNameMeans_AndCountEveryNamesRecords()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        var before = world.Clock.GetUtcNow().AddMinutes(-1);
        await WriteAsync(world, Study("ctg-nct90000001", "First", "MK-3475", "NSCLC"), Study("ctg-nct90000002", "Second", "Pembrolizumab 200 mg", "NSCLC"));
        var (workspace, person) = (Guid.NewGuid(), Guid.NewGuid());
        await using (var db = world.Context())
            foreach (var owner in new Guid?[] { person, null })
                await new FollowStore(db).AddFollowsAsync(workspace, owner, [
                    Follow.Create(workspace, owner, FollowKind.Subject, SubjectKey.Id(SubjectKind.Intervention, "MK-3475"), "MK-3475", before),
                    Follow.Create(workspace, owner, FollowKind.Subject, SubjectKey.Id(SubjectKind.Intervention, "Pembrolizumab 200 mg"), "Pembrolizumab 200 mg", before.AddSeconds(1))
                ], default);

        await JoinAsync(world);

        await using (var db = world.Context())
        {
            var follows = await new FollowStore(db).FollowsAsync(workspace, person, default);
            follows.Should().ContainSingle(f => f.UserId == null, "both names mean one drug, on the team's list too");
            var follow = follows.Should().ContainSingle(f => f.UserId == person, "both names mean one drug").Which;
            (follow.TargetId, follow.Label).Should().Be((Pembrolizumab, "Pembrolizumab"));
            var view = new FeedFollow(Guid.NewGuid(), FollowKind.View, "v", ExploreCriteria.All with { Query = "keytruda" });
            var counts = await new FeedReader(db).CountsAsync(new FeedCriteria(before, [new FeedFollow(follow.Id, follow.TargetKind, follow.TargetId), view]), default);
            counts.ByFollow.Should().BeEquivalentTo(new Dictionary<Guid, int> { [follow.Id] = 2, [view.Id] = 2 });

            // By name: one no record has yet, and one that nearly is a name.
            var store = new FollowStore(db);
            (await store.KnownNamesAsync(["opdivo"], default))["opdivo"].Should().ContainSingle().Which.Label.Should().Be("Nivolumab");
            (await store.TargetsAsync(FollowKind.Subject, [SubjectKey.Id(SubjectKind.Intervention, "MK-3475")], default)).Values
                .Should().Equal(new FollowSuggestion(FollowKind.Subject, Pembrolizumab, "Pembrolizumab"));
            (await store.ClosestAsync(["Pembrolizumb"], 3, default))["Pembrolizumb"].Should().Contain(new FollowSuggestion(FollowKind.Subject, Pembrolizumab, "Pembrolizumab"));
        }
    }

    [PostgresFact]
    public async Task WhatStudiesRegister_NamesANewDrug_AndTheMatchComesApartWhenTheyNoLongerSayIt()
    {
        await using var world = await ExploreWorld.CreateAsync(seed: false);
        await WriteAsync(world, Study("ctg-nct90000001", "First", "AB-1234", "NSCLC", "examplanib"), Study("ctg-nct90000002", "Second", "Examplanib", "NSCLC", "AB-1234"),
            Study("ctg-nct90000003", "Third", "CMS-D001 50 mg", "NSCLC"), Study("ctg-nct90000004", "Fourth", "CMS-D001 100 mg", "NSCLC"));
        await JoinAsync(world);
        await using (var db = world.Context())
        {
            (await MeaningsAsync(db)).Should().Contain("AB-1234", "Examplanib").And.Contain("CMS-D001 50 mg", "CMS-D001").And.Contain("CMS-D001 100 mg", "CMS-D001");
        }

        await WriteAsync(world, Study("ctg-nct90000001", "First", "AB-1234", "NSCLC"), Study("ctg-nct90000002", "Second", "Examplanib", "NSCLC"));
        await JoinAsync(world);
        await using (var db = world.Context())
        {
            (await MeaningsAsync(db)).Should().NotContainKey("AB-1234");
            (await db.DevelopmentSubjects.AsNoTracking().Where(s => s.DevelopmentId == "ctg-nct90000001").Select(s => s.SubjectId).ToListAsync())
                .Should().Contain(SubjectKey.Id(SubjectKind.Intervention, "AB-1234"));
        }
    }

    private static Task<Dictionary<string, string>> MeaningsAsync(IntelligenceDbContext db) =>
        db.Subjects.AsNoTracking().Where(s => s.SameAsId != null)
            .Join(db.Subjects, s => s.SameAsId, m => m.Id, (s, m) => new { s.Label, Means = m.Label }).ToDictionaryAsync(s => s.Label, s => s.Means);

    private static async Task<SubjectJoinResult> JoinAsync(ExploreWorld world)
    {
        await using var db = world.Context();
        return await new SubjectNameJoiner(db).RunAsync(default);
    }

    private static async Task WriteAsync(ExploreWorld world, params DevelopmentDraft[] drafts)
    {
        await using var db = world.Context();
        await world.Writer(db).UpsertAsync(drafts.Select(d => new ClassifiedDraft(d, DevelopmentClassification.None)).ToList());
    }

    private static DevelopmentDraft Study(string id, string title, string drug, string condition, params string[] otherNames)
    {
        var draft = ExploreWorld.StudyDraft(id, title, summary: $"{title} with {drug} for {condition}.");
        if (otherNames.Length > 0)
            draft.Facts[DevelopmentFacts.OtherNames] = new JsonObject { [drug] = new JsonArray([.. otherNames.Select(n => (JsonNode?)n)]) };
        return draft with
        {
            Subjects = [new DraftSubject(SubjectKind.Organization, "AbbVie", "Lead sponsor"), new DraftSubject(SubjectKind.Intervention, drug, "Drug"),
                new DraftSubject(SubjectKind.Condition, condition, "Condition")]
        };
    }
}
