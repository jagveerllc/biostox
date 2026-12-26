using System.Net.Http.Json;
using Biostox.Application.Follows;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Jagveer.Platform.Contracts.Accounts;
using Jagveer.Platform.Runtime.Email;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Follows;

/// <summary>
/// The email summary's content on a migrated, seeded database (docs/workspaces.md "Email summaries"): New's records for the
/// time it covers, from the workspaces the person can open now. Needs <c>BIOSTOX_TEST_POSTGRES</c>.
/// </summary>
public sealed class DigestWriterTests
{
    private static readonly ClaimWorkspace Acme = ClaimWorkspace.Team();
    private static readonly ClaimWorkspace Lab = ClaimWorkspace.Team(slug: "lab", name: "Lab");

    [PostgresFact]
    public async Task ASummary_ListsWhatIsNewInWhatThePersonFollows()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var ada = await factory.SignInAsync("Ada", Acme, Lab);
        await database.ExecuteAsync(AlertFeedsApiTests.Arrive);
        (await WriteAsync(factory)).Should().BeNull("Ada follows nothing");

        // What the team follows counts for each of its members.
        await FollowAsync(ada, "acme", team: true);
        var one = (await WriteAsync(factory))!;
        one.Intro.Should().StartWith("This is new in what you and your team follow.");
        one.Subject.Should().MatchRegex(@"^[\d,]+ new records in Acme$");
        one.Action.Should().Be(new EmailAction("Open New", $"{TestAccounts.PublicUrl}/w/acme/new"));
        one.Items.Should().HaveCount(DigestWriter.MaxArrived)
            .And.OnlyContain(i => i.Url!.StartsWith($"{TestAccounts.PublicUrl}/w/acme/d/") && i.Text!.EndsWith("\nMatches: Biopharma."));

        // A record that was there before changed: its lines say what.
        var id = Uri.UnescapeDataString(one.Items[0].Url!.Split('/')[^1]);
        await database.ExecuteAsync($"""
            UPDATE "Developments" SET "FirstSeenAt" = now() - interval '60 days' WHERE "Id" = '{id}';
            INSERT INTO "DevelopmentChanges" ("DevelopmentId", "DetectedAt", "Field", "Before", "After")
            VALUES ('{id}', now() - interval '1 minute', 'status', 'RECRUITING', 'COMPLETED')
            """);
        var changed = (await WriteAsync(factory))!;
        changed.Subject.Should().EndWith(" new records and 1 record changed in Acme");
        changed.Items[^1].Title.Should().StartWith("Changed: ");
        changed.Items[^1].Text.Should().Be("Status: Recruiting → Completed.\nMatches: Biopharma.");

        // Two workspaces share the room, each under its own heading.
        await FollowAsync(ada, "lab");
        var two = (await WriteAsync(factory))!;
        two.Subject.Should().EndWith(" new records and 2 records changed in 2 workspaces");
        two.Action.Should().BeNull();
        two.Items.Should().HaveCount(2 * (1 + DigestWriter.MaxArrived / 2 + 1));
        two.Items.Where(i => i.Url!.EndsWith("/new")).Select(i => (i.Title, i.Url)).Should().BeEquivalentTo(
            [("Acme", $"{TestAccounts.PublicUrl}/w/acme/new"), ("Lab", $"{TestAccounts.PublicUrl}/w/lab/new")]);
        two.Items[0].Text.Should().EndWith(" new records and 1 record changed");

        // Nothing arrived before.
        (await WriteAsync(factory, daysAgo: 30)).Should().BeNull();

        // Accounts says that Ada left one team, and that the other has no Biostox any more.
        Now(Lab with { Revision = 2 });
        (await WriteAsync(factory))!.Subject.Should().EndWith(" in Lab");
        Now(Lab with { Product = "another", Revision = 3 });
        (await WriteAsync(factory)).Should().BeNull();
        (await WriteAsync(factory, "Eve")).Should().BeNull("Eve never signed in to Biostox");

        void Now(params ClaimWorkspace[] teams)
        {
            factory.Accounts.Token("Ada", ClaimWorkspace.Claim([ClaimWorkspace.Personal("Ada"), .. teams]));
            factory.ForgetAnswers();
        }
    }

    private static async Task FollowAsync(HttpClient client, string workspace, bool team = false) =>
        (await client.PostAsJsonAsync($"/api/workspaces/{workspace}/follows", new { kind = "domain", targetId = "biopharma", team })).EnsureSuccessStatusCode();

    private static async Task<Digest?> WriteAsync(BiostoxApiFactory factory, string name = "Ada", int daysAgo = 0)
    {
        var to = DateTimeOffset.UtcNow.AddDays(-daysAgo);
        await using var scope = factory.Services.CreateAsyncScope();
        return await ActivatorUtilities.CreateInstance<DigestWriter>(scope.ServiceProvider)
            .WriteAsync(TestAccounts.Sub(name), new DigestWindow(DigestPeriod.Daily, to.AddDays(-1), to), default);
    }
}
