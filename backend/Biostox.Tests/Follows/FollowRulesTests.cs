using Biostox.Application.Explore;
using Biostox.Application.Follows;
using Biostox.Application.Workspaces;
using Biostox.Domain.Follows;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Jagveer.Platform.Runtime.Workspaces;
using Xunit;

namespace Biostox.Tests.Follows;
using Jagveer.Platform.Contracts.Problems;

public sealed class FollowRulesTests
{
    [Fact]
    public void NewCursor_RoundTripsToTheTick_AndRejectsAnythingElse()
    {
        var cursor = new NewCursor(DateTimeOffset.Parse("2026-11-01T00:00:00Z"),
            new DateTimeOffset(2026, 11, 3, 7, 29, 38, TimeSpan.Zero).AddTicks(6924510), "ctg-nct07911553", 1834);
        NewCursor.Parse(cursor.Encode()).Should().Be(cursor);
        var partial = cursor with { CountsFrom = DateTimeOffset.Parse("2026-10-01T00:00:00.0000001Z") };
        NewCursor.Parse(partial.Encode()).Should().Be(partial);
        var changes = partial with { Changes = true, SnapshotAt = cursor.FirstSeenAt };
        NewCursor.Parse(changes.Encode()).Should().Be(changes);
        cursor.Encode().Should().MatchRegex("^[A-Za-z0-9_-]+$");

        foreach (var bad in new[] { "", "bm90LWEtY3Vyc29y", "%%%", new ExploreCursor(DateOnly.MinValue, "x", 1, 0).Encode() })
            FluentActions.Invoking(() => NewCursor.Parse(bad)).Should().Throw<ExploreFilterException>().Which.Filter.Should().Be("cursor");
    }

    [Fact]
    public void NewsWindow_StartsAtTheMarker_SevenDaysBackWithoutOne_AndNeverMoreThanAYear()
    {
        var now = DateTimeOffset.Parse("2026-12-07T12:00:00Z");
        NewFeed.WindowStart(null, now).Should().Be(now.AddDays(-7));
        NewFeed.WindowStart(now.AddHours(-3), now).Should().Be(now.AddHours(-3));
        NewFeed.WindowStart(now.AddDays(-29), now).Should().Be(now.AddDays(-29));
        NewFeed.WindowStart(now.AddDays(-400), now).Should().Be(now.AddDays(-365));
    }

    [Fact]
    public void SavedViewNames_AreTrimmedCollapsedAndComparedIgnoringCase()
    {
        var now = DateTimeOffset.UtcNow;
        var view = SavedView.Create(Guid.NewGuid(), Guid.NewGuid(), "\t Heart \n  Trials ", "{}", now);
        view.Name.Should().Be("Heart Trials");
        view.NormalizedName.Should().Be("heart trials");
        FluentActions.Invoking(() => view.Update("   ", "{}", now)).Should().Throw<RuleException>();
        FluentActions.Invoking(() => view.Update(new string('x', SavedView.MaxNameLength + 1), "{}", now)).Should().Throw<RuleException>();
    }

    [Fact]
    public void Follows_NeedAKnownKindAndATarget_AndKeepShortLabels()
    {
        var follow = Follow.Create(Guid.NewGuid(), Guid.NewGuid(), FollowKind.Subject, "organization-0123456789abcdef", new string('L', 400),
            DateTimeOffset.UtcNow);
        follow.Label.Should().HaveLength(Follow.MaxLabelLength).And.EndWith("…");
        FluentActions.Invoking(() => Follow.Create(Guid.NewGuid(), Guid.NewGuid(), "planet", "mars", "Mars", DateTimeOffset.UtcNow))
            .Should().Throw<RuleException>();
        FluentActions.Invoking(() => Follow.Create(Guid.Empty, Guid.NewGuid(), FollowKind.Domain, "food", "Food", DateTimeOffset.UtcNow))
            .Should().Throw<RuleException>();
    }

    [Fact]
    public void StoredQueries_ReadBack_AndAnUnreadableOneOpensTheDefaultView()
    {
        var query = new SavedViewQuery("network")
        {
            Q = "CRISPR", Domains = ["biopharma"], Subject = "organization-0123456789abcdef", Since = "all", Kinds = ["Preprint"], Study = ["Phase3"]
        };
        SavedViewRules.Parse(SavedViewRules.Serialize(query)).Should().BeEquivalentTo(query);
        SavedViewRules.Parse(SavedViewRules.Serialize(query with { Kinds = null })).Kinds.Should().BeEmpty("a view saved before kinds reads as every kind");
        SavedViewRules.Parse("{\"q\":\"CRISPR\"}").Should().BeEquivalentTo(
            new SavedViewQuery("body") { Q = "CRISPR", Domains = [], Since = "all", Kinds = [], Study = [] }, "a query without a window opens Explore's default");
        SavedViewRules.Parse("not json").Lens.Should().Be("body");
        query.Criteria().Should().BeEquivalentTo(new ExploreCriteria(null, "CRISPR", ["biopharma"], null, "organization-0123456789abcdef", null, null,
            ["Preprint"], ["Phase3"]));
        SavedViewRules.Lenses.Should().Contain("production").And.NotContain("bioprocess").And.HaveCount(10);
    }

    [Theory]
    [InlineData(WorkspaceRole.Owner, false, true)]
    [InlineData(WorkspaceRole.Admin, false, true)]
    [InlineData(WorkspaceRole.Member, true, true)]
    [InlineData(WorkspaceRole.Member, false, false)]
    [InlineData(WorkspaceRole.Viewer, true, false)]
    public void SavedViews_AreChangedByTheirCreatorWhileAMember_OrByAdminsAndOwners(WorkspaceRole role, bool creator, bool allowed)
    {
        var user = new User("user|someone", "Someone");
        var workspace = ClaimWorkspace.Team().Stored();
        var view = SavedView.Create(workspace.Id, creator ? user.Id : Guid.NewGuid(), "View", "{}", DateTimeOffset.UtcNow);
        var caller = new WorkspaceCaller(user, workspace, role, WorkspaceEntitlements.NotIncluded);
        SavedViewRules.CanEdit(caller, view).Should().Be(allowed);
        var require = () => SavedViewRules.RequireEdit(caller, view);
        if (allowed)
            require.Should().NotThrow();
        else
            require.Should().Throw<RuleException>();
    }
}
