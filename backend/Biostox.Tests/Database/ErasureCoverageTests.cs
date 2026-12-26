using System.Net;
using Biostox.Application.Follows;
using Biostox.Application.Notes;
using Biostox.Domain.Assistant;
using Biostox.Domain.Catalogs;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Workspaces;
using Biostox.Infrastructure.Database;
using Biostox.Infrastructure.Intelligence;
using Biostox.Infrastructure.Workspaces;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Jagveer.Platform.Contracts.Problems;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Channels;
using Jagveer.Platform.Runtime.SignIn;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Database;

/// <summary>
/// Keeps account and team deletion (docs/workspaces.md "Account deletion", "Team deletion") complete as features add
/// tables. Every column that can name a person (a user ID, a subject) or a workspace is listed in
/// <see cref="Columns"/> with what the erasers do with it, and a new one fails
/// <see cref="EveryColumnNamingAPersonOrAWorkspace_IsListed"/> until it is. The PostgreSQL tests then seed a row for
/// every listed column and check that, once the person or the team is erased, no row names them any more, apart from
/// the reviewed exceptions (<see cref="Erasure.Kept"/>).
/// </summary>
public sealed class ErasureCoverageTests
{
    /// <summary>What the erasers do with a column.</summary>
    public enum Erasure
    {
        /// <summary>Names a person: once their account is erased, no row holds their ID or subject.</summary>
        Person,

        /// <summary>Names a workspace: once a team, or a Personal workspace with its account, is erased, no row holds its ID.</summary>
        Workspace,

        /// <summary>Points at another row (a thread, a saved view), erased with the person or workspace that row belongs to.</summary>
        Reference,

        /// <summary>Kept on purpose, for the reason given.</summary>
        Kept
    }

    /// <summary>
    /// Every column (<c>Table.Column</c>) of every context that holds a <see cref="Guid"/> other than its own row's
    /// <c>Id</c>, or a subject. Adding one means deciding what account and team deletion
    /// do with it: change <c>AccountEraser</c> and <c>TeamEraser</c>, list it here, and seed it in <see cref="SeedAsync"/>.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (Erasure Erasure, string Why)> Columns =
        new Dictionary<string, (Erasure, string)>
        {
            // People and workspaces
            ["Users.Sub"] = (Erasure.Person, "the person is deleted"),
            ["DeletedAccounts.Subject"] = (Erasure.Kept, "a deleted person is never let in or added again"),
            ["WorkspaceAddresses.Subject"] = (Erasure.Kept, "the shared packages' worker deletes it after this app's eraser"),
            ["PlanEnds.Subject"] = (Erasure.Kept, "the shared packages' worker deletes it after this app's eraser"),
            ["AgentKeys.Subject"] = (Erasure.Kept, "the shared packages' worker deletes it after this app's eraser"),
            ["WorkspaceMembers.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["WorkspaceMembers.UserId"] = (Erasure.Person, "deleted"),

            // Briefings
            ["Briefings.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["Briefings.CommentBy"] = (Erasure.Person, "cleared, with what they said"),
            ["Channels.OwnerId"] = (Erasure.Workspace, "deleted"),
            ["ChannelPosts.ChannelId"] = (Erasure.Reference, "its channel, which it is deleted with"),

            // Intelligence: follows, New, saved views, feeds
            ["Follows.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["Follows.UserId"] = (Erasure.Person, "deleted"),
            ["FeedMarkers.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["FeedMarkers.UserId"] = (Erasure.Person, "deleted"),
            ["FeedReviews.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["FeedReviews.UserId"] = (Erasure.Person, "deleted"),
            ["SavedViews.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["SavedViews.CreatedBy"] = (Erasure.Person, "a team's views stay, by a former member (cleared)"),
            ["AlertFeeds.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["AlertFeeds.UserId"] = (Erasure.Person, "deleted"),
            ["AlertFeeds.ViewId"] = (Erasure.Reference, "a saved view of the feed's workspace"),

            // Intelligence: notes on records
            ["RecordCards.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["RecordCards.AssigneeId"] = (Erasure.Person, "cleared, and the card goes when nothing else is on it"),
            ["RecordNotes.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["RecordNotes.AuthorId"] = (Erasure.Person, "a team's notes stay, by a former member (cleared)"),

            // Intelligence: Ask
            ["AssistantThreads.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["AssistantThreads.UserId"] = (Erasure.Person, "deleted"),
            ["AssistantRuns.WorkspaceId"] = (Erasure.Workspace, "deleted"),
            ["AssistantRuns.UserId"] = (Erasure.Person, "deleted"),
            ["AssistantRuns.ThreadId"] = (Erasure.Reference, "its thread, which it is deleted with"),

            // Intelligence: Catalogs
            ["CatalogSuggestions.WorkspaceId"] = (Erasure.Workspace, "pending ones deleted, decided ones cleared"),
            ["CatalogSuggestions.SubmittedBy"] = (Erasure.Person, "pending ones deleted, decided ones cleared"),
            ["CatalogSuggestions.ReviewedBy"] = (Erasure.Person, "cleared; the decision stays in the curators' history"),

            // Intelligence: names of drugs and conditions
            ["SubjectNameSuggestions.ReviewedBy"] = (Erasure.Person, "cleared; the decision stays")
        };

    [Fact]
    public void EveryColumnNamingAPersonOrAWorkspace_IsListed()
    {
        var found = NamingColumns().ToList();

        found.Except(Columns.Keys).Should().BeEmpty(
            "a column that names a person or a workspace must be erased with them: change AccountEraser and TeamEraser, " +
            "then list it in ErasureCoverageTests.Columns and seed it in SeedAsync");
        Columns.Keys.Except(found).Should().BeEmpty("listed columns must exist");
    }

    /// <summary>The columns <see cref="Columns"/> must list, as <c>Table.Column</c>.</summary>
    private static IEnumerable<string> NamingColumns()
    {
        foreach (var contextType in MigrationModelTests.ContextTypes)
        {
            using var context = MigrationModelTests.CreateDesignTimeContext(contextType);
            foreach (var entity in context.GetService<IDesignTimeModel>().Model.GetEntityTypes())
            {
                if (entity.GetTableName() is not { } table)
                    continue;
                var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
                foreach (var property in entity.GetProperties().Where(Names))
                    yield return $"{table}.{property.GetColumnName(store)}";
            }
        }
    }

    private static bool Names(IProperty property)
    {
        var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        if (type == typeof(Guid))
            return !(property.Name == "Id" && property.IsPrimaryKey());
        return type == typeof(string)
               && (property.Name.EndsWith("Sub", StringComparison.Ordinal) || property.Name == "Subject");
    }

    [PostgresFact]
    public async Task AccountErasure_LeavesNothingThatNamesThePersonOrTheirPersonalWorkspace_AndKeepsTheTeamsContent()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        await factory.SignInAsync("Ada", ClaimWorkspace.Team("owner"));
        var member = await factory.SignInAsync("Bob", ClaimWorkspace.Team("member"));
        var ids = await IdsAsync(factory);
        var (ada, bob, personal, acme) = (ids["user|ada"], ids["user|bob"], ids["ws_ada"], ids["ws_acme"]);
        var now = DateTimeOffset.UtcNow;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await SeedAsync(scope.ServiceProvider, personal, ada, now);
            await SeedAsync(scope.ServiceProvider, acme, ada, now);
            await SeedAsync(scope.ServiceProvider, acme, bob, now);
            var intelligence = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
            // Decided suggestions: one Ada made, one she reviewed, one from her Personal workspace.
            intelligence.CatalogSuggestions.AddRange(
                Decided(acme, submittedBy: ada, reviewer: bob, now),
                Decided(acme, submittedBy: bob, reviewer: ada, now),
                Decided(personal, submittedBy: ada, reviewer: bob, now));
            var name = SubjectNameSuggestion.Suggest(SubjectKind.Intervention, "Examplia", "intervention-0123456789abcdef", "Examplumab", "Its brand.", "stub", now);
            name.Decide(approve: true, ada, now);
            intelligence.SubjectNameSuggestions.Add(name);
            await intelligence.SaveChangesAsync();
        }

        foreach (var column in Listed(Erasure.Person))
            (await CountAsync(database, column, PersonValue(column, ada))).Should().BeGreaterThan(0, $"the test seeds {column}");
        foreach (var column in Listed(Erasure.Workspace))
            (await CountAsync(database, column, personal)).Should().BeGreaterThan(0, $"the test seeds {column} in the Personal workspace");

        await using (var scope = factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<IAccountEraser>().EraseAsync("user|ada", default);

        foreach (var column in Listed(Erasure.Person))
            (await CountAsync(database, column, PersonValue(column, ada))).Should().Be(0, $"{column} must not name an erased person");
        foreach (var column in Listed(Erasure.Workspace))
        {
            (await CountAsync(database, column, personal)).Should().Be(0, $"{column} must not name an erased Personal workspace");
            (await CountAsync(database, column, acme)).Should().BeGreaterThan(0, $"the team keeps its {column} rows");
        }
        (await IdsAsync(factory)).Keys.Should().BeEquivalentTo("user|bob", "ws_bob", "ws_acme");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var intelligence = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
            (await intelligence.SavedViews.CountAsync(v => v.WorkspaceId == acme && v.CreatedBy == Guid.Empty))
                .Should().Be(1, "Ada's view stays in the team, by a former member");
            (await intelligence.CatalogSuggestions.CountAsync(s => s.Status != CatalogSuggestionStatus.Pending))
                .Should().Be(3, "decided suggestions stay in the curators' history");
            var card = await intelligence.RecordCards.Include(c => c.Notes).SingleAsync(c => c.WorkspaceId == acme && c.AssigneeId == null);
            card.Notes.Select(n => n.AuthorId).Should().BeEquivalentTo([Guid.Empty, bob], "her note stays, and the record that was only hers has no card");
        }

        var views = await member.GetAsync("/api/workspaces/acme/views");
        views.StatusCode.Should().Be(HttpStatusCode.OK);
        (await views.Content.ReadAsStringAsync()).Should().Contain("Former member");
    }

    [PostgresFact]
    public async Task ADeletedPerson_IsntAddedAgain_ByARequestThatWasWaiting()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkspacesDbContext>();
        db.Add(new DeletedAccount { Subject = "user|ada", DeletedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        // The check before every request comes first. This is one that passed it just before the account was deleted.
        var save = () => scope.ServiceProvider.GetRequiredService<ISignInStore>().SaveAsync(new SignedInPerson("user|ada", "Ada", null, false, null), null, default);

        await save.Should().ThrowAsync<AccountDeletedException>();
        (await db.Users.CountAsync()).Should().Be(0);
    }

    [PostgresFact]
    public async Task TeamErasure_LeavesNothingThatNamesTheTeam_AndKeepsTheOtherTeams()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        await factory.SignInAsync("Ada", ClaimWorkspace.Team("owner"), ClaimWorkspace.Team("owner", "beta"));
        await factory.SignInAsync("Bob", ClaimWorkspace.Team("member"), ClaimWorkspace.Team("member", "beta"));
        var ids = await IdsAsync(factory);
        var (ada, bob, acme, beta) = (ids["user|ada"], ids["user|bob"], ids["ws_acme"], ids["ws_beta"]);
        var now = DateTimeOffset.UtcNow;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await SeedAsync(scope.ServiceProvider, acme, ada, now);
            await SeedAsync(scope.ServiceProvider, acme, bob, now);
            await SeedAsync(scope.ServiceProvider, beta, bob, now);
            var intelligence = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
            intelligence.CatalogSuggestions.AddRange(Decided(acme, ada, bob, now), Decided(beta, ada, bob, now));
            await intelligence.SaveChangesAsync();
        }

        foreach (var column in Listed(Erasure.Workspace))
            (await CountAsync(database, column, acme)).Should().BeGreaterThan(0, $"the test seeds {column}");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var teams = scope.ServiceProvider.GetRequiredService<ITeamEraser>();
            (await teams.ListAsync(null, 1, default)).Should().Equal("ws_acme");
            (await teams.ListAsync("ws_acme", 10, default)).Should().Equal(["ws_beta"], "Personal workspaces go with their person");
            await teams.EraseAsync("ws_acme", 8, default);
            await teams.EraseAsync("ws_acme", 8, default);
        }

        foreach (var column in Listed(Erasure.Workspace))
        {
            (await CountAsync(database, column, acme)).Should().Be(0, $"{column} must not name an erased team");
            (await CountAsync(database, column, beta)).Should().BeGreaterThan(0, $"another team keeps its {column} rows");
        }
        (await IdsAsync(factory)).Should().NotContainKey("ws_acme").And.HaveCount(5);
        await using (var scope = factory.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>().CatalogSuggestions
                .CountAsync(s => s.Status != CatalogSuggestionStatus.Pending)).Should().Be(2, "decided suggestions stay in the curators' history");
    }

    /// <summary>
    /// One row of everything a person can have in a workspace: a follow, New's marker and a review, a saved view
    /// and a feed of it, a note and an assigned record, an Ask thread with a turn, a pending catalog suggestion and an
    /// API key. And the workspace's channel, with a comment for its next briefing.
    /// </summary>
    private static async Task SeedAsync(IServiceProvider services, Guid workspaceId, Guid userId, DateTimeOffset now)
    {
        var intelligence = services.GetRequiredService<IntelligenceDbContext>();
        var view = SavedView.Create(workspaceId, userId, $"View {Guid.NewGuid():N}", "{}", now);
        intelligence.SavedViews.Add(view);
        intelligence.Follows.Add(Follow.Create(workspaceId, userId, FollowKind.View, view.Id.ToString(), view.Name, now));
        var secret = Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()) + Convert.ToHexStringLower(Guid.NewGuid().ToByteArray());
        intelligence.AlertFeeds.Add(AlertFeed.Create(workspaceId, userId, AlertFeedKind.View, view.Id, secret[..AlertFeed.PrefixLength],
            secret, now));
        var thread = AssistantThread.Start(workspaceId, userId, "What changed?", now);
        intelligence.Add(thread);
        intelligence.Add(AssistantRun.Start(thread.Id, workspaceId, userId, "What changed?", new AssistantContext(null, null), now));
        intelligence.CatalogSuggestions.Add(CatalogSuggestion.Submit(workspaceId, userId, "Tool",
            $"https://{Guid.NewGuid():N}.example.org", "datasets", "A tool", now));
        await intelligence.SaveChangesAsync();
        var follows = services.GetRequiredService<IFollowStore>();
        var arrival = await intelligence.Developments.Where(d => !d.IsBackfill).OrderBy(d => d.Id)
            .Select(d => new { d.Id, d.FirstSeenAt }).FirstAsync();
        await follows.AdvanceSeenAsync(workspaceId, userId, arrival.FirstSeenAt.AddMinutes(-1), now, default);
        (await follows.ReviewAsync(workspaceId, userId, arrival.Id, false, arrival.FirstSeenAt, default)).Should().BeTrue();
        // Each person notes something about one record and has another.
        var notes = services.GetRequiredService<INoteStore>();
        await notes.ChangeAsync(workspaceId, arrival.Id, card => card.AddNote(userId, "Ask the sponsor.", now), default);
        var next = await intelligence.Developments.Where(d => d.Id != arrival.Id && !intelligence.RecordCards.Any(c => c.WorkspaceId == workspaceId && c.DevelopmentId == d.Id))
            .OrderBy(d => d.Id).Select(d => d.Id).FirstAsync();
        await notes.ChangeAsync(workspaceId, next, card => card.Assign(userId, now), default);

        var workspaces = services.GetRequiredService<WorkspacesDbContext>();
        // A workspace has one of these.
        if (!await workspaces.Briefings.AnyAsync(b => b.WorkspaceId == workspaceId))
        {
            var briefing = new Briefing(workspaceId);
            briefing.Say(userId, "Read this");
            workspaces.Briefings.Add(briefing);
            workspaces.Add(new Channel { OwnerId = workspaceId });
        }
        await workspaces.SaveChangesAsync();
    }

    private static CatalogSuggestion Decided(Guid workspaceId, Guid submittedBy, Guid reviewer, DateTimeOffset now)
    {
        var suggestion = CatalogSuggestion.Submit(workspaceId, submittedBy, "Decided", $"https://{Guid.NewGuid():N}.example.org",
            "datasets", "A tool", now.AddDays(-2));
        suggestion.Reject(reviewer, "Out of scope", now.AddDays(-1));
        return suggestion;
    }

    private static IEnumerable<string> Listed(Erasure erasure) => Columns.Where(c => c.Value.Erasure == erasure).Select(c => c.Key);

    private static object PersonValue(string column, Guid ada) => column == "Users.Sub" ? "user|ada" : ada;

    /// <summary>Rows whose <paramref name="column"/> (<c>Table.Column</c>) holds <paramref name="value"/>.</summary>
    private static Task<long> CountAsync(TemporaryDatabase database, string column, object value)
    {
        var (table, name) = (column[..column.IndexOf('.')], column[(column.IndexOf('.') + 1)..]);
        var literal = value switch
        {
            Guid id => $"'{id}'::uuid",
            string text => $"'{text.Replace("'", "''")}'",
            _ => throw new ArgumentException($"Unexpected value {value}", nameof(value))
        };
        return database.ScalarAsync($"""SELECT count(*) FROM "{table}" WHERE "{name}" = {literal}""");
    }

    /// <summary>The IDs here of everyone and every workspace, by their ID in Accounts.</summary>
    private static async Task<Dictionary<string, Guid>> IdsAsync(BiostoxApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkspacesDbContext>();
        var people = await db.Users.ToDictionaryAsync(u => u.Sub, u => u.Id);
        return people.Concat(await db.Workspaces.ToDictionaryAsync(w => w.ExternalId, w => w.Id)).ToDictionary();
    }
}
