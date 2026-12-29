using Biostox.Infrastructure.Database;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Database;

/// <summary>
/// Checks the DbContexts and their migrations without a database.
/// </summary>
public class MigrationModelTests
{
    [Fact]
    public void Every_context_is_in_the_database()
    {
        var all = typeof(BiostoxDatabase).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(DbContext)) && !t.IsAbstract);

        ContextTypes.Should().BeEquivalentTo(all);
    }

    /// <summary>
    /// All contexts share one schema, so tables, and index and constraint names (which are relations in
    /// PostgreSQL), must be unique across contexts.
    /// </summary>
    [Fact]
    public void Contexts_DoNotShareTableIndexOrConstraintNames()
    {
        var owners = new Dictionary<string, string>();
        var collisions = new List<string>();

        foreach (var contextType in ContextTypes)
        {
            using var context = CreateDesignTimeContext(contextType);
            var model = context.GetService<IDesignTimeModel>().Model.GetRelationalModel();

            var names = model.Tables.SelectMany(table =>
                new[] { table.Name }
                    .Concat(table.Indexes.Select(i => i.Name))
                    .Concat(table.UniqueConstraints.Select(c => c.Name))
                    .Concat(table.ForeignKeyConstraints.Select(c => c.Name))
                    .Select(name => $"{table.Schema ?? "public"}.{name}"))
                .Distinct();

            foreach (var name in names)
            {
                if (owners.TryGetValue(name, out var owner))
                    collisions.Add($"{name} ({owner} and {contextType.Name})");
                else
                    owners[name] = contextType.Name;
            }
        }

        collisions.Should().BeEmpty();
        owners.Keys.Where(k => !k.Contains(".PK_") && !k.Contains(".AK_") && !k.Contains(".IX_") && !k.Contains(".FK_"))
            .Should().BeEquivalentTo(
                "public.Users", "public.DeletedAccounts",
                "public.FeedCursors", "public.UsageSettlements", "public.WorkspaceAddresses", "public.PlanEnds",
                "public.Workspaces", "public.WorkspaceMembers", "public.AgentKeys",
                "public.Briefings", "public.Channels", "public.ChannelPosts",
                "public.Developments", "public.DevelopmentStructures", "public.Subjects", "public.SubjectNames",
                "public.SubjectNameSuggestions", "public.DevelopmentSubjects",
                "public.DevelopmentPlaces", "public.PlaceCells", "public.Issuers", "public.DevelopmentIssuers", "public.SourceStates",
                "public.DevelopmentChanges", "public.StudyPublications", "public.PublicationNotices",
                "public.MarketQuotes", "public.MarketBars", "public.CompanyFacts",
                "public.IngestionAiUsage", "public.EnrichmentAttempts",
                "public.Follows", "public.FeedMarkers", "public.FeedReviews", "public.SavedViews", "public.AlertFeeds",
                "public.RecordCards", "public.RecordNotes",
                "public.CatalogItems", "public.CatalogMemberships", "public.CatalogSuggestions", "public.CurationReceipts",
                "public.AssistantThreads", "public.AssistantRuns");
    }

    private static readonly ServiceProvider Services =
        new ServiceCollection().AddBiostoxDatabase(new ConfigurationBuilder().AddInMemoryCollection([new("Database:Host", "none")]).Build())
            .BuildServiceProvider();

    internal static IReadOnlyList<Type> ContextTypes { get; } =
        [.. new ServiceCollection().AddBiostoxDatabase(new ConfigurationBuilder().Build()).Select(x => x.ServiceType).Where(x => x.IsSubclassOf(typeof(DbContext)))];

    internal static DbContext CreateDesignTimeContext(Type contextType) => (DbContext)Services.CreateScope().ServiceProvider.GetRequiredService(contextType);
}
