using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using Biostox.Application.Workspaces;
using Biostox.Tests.TestSupport;
using Jagveer.Platform.Contracts.Problems;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Workspaces;

/// <summary>The copy of what a workspace keeps, which its Owners and Admins can take along.</summary>
public sealed class ExportWorkspaceTests
{
    private const string Record = "ctg-nct07911553";
    private const string Acme = "/api/workspaces/acme";

    [Fact]
    public async Task TemporaryZip_IsPrivateAndRejectsExcessBytesBeforeWriting()
    {
        await using var file = ExportWorkspaceHandler.CreateFile();
        if (!OperatingSystem.IsWindows())
            File.GetUnixFileMode(file.SafeFileHandle).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await using var zip = new ArchiveOutput(file, limit: 10);
        await zip.WriteAsync(new byte[6]);
        zip.Write(new byte[4], 0, 4);
        Assert.Throws<RuleException>(() => zip.WriteByte(0));
        await Assert.ThrowsAsync<RuleException>(async () => await zip.WriteAsync(new byte[1]));
        file.Length.Should().Be(10);
    }

    [PostgresFact]
    public async Task AnOwnerGetsWhatTheWorkspaceKeeps_AndNothingThatOthersKeep()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var alice = await factory.SignInAsync("Alice", ClaimWorkspace.Team("owner"));
        var bob = await factory.SignInAsync("Bob", ClaimWorkspace.Team("member"));
        var eve = await factory.SignInAsync("Eve", ClaimWorkspace.Team("owner", "beta"));
        await DoneAsync(bob.PostAsJsonAsync($"{Acme}/notes/{Record}", new { text = "=1+1\nAsk about \"arm B\"" }));
        foreach (var tag in new[] { "lymphoma", "to call" })
            await DoneAsync(alice.PostAsJsonAsync($"{Acme}/notes/{Record}/tags", new { tag }));
        await DoneAsync(bob.PostAsJsonAsync($"{Acme}/views", new { name = "Hearts", query = new { structure = "heart" } }));
        await DoneAsync(bob.PostAsJsonAsync($"{Acme}/follows", new { kind = "structure", targetId = "heart", team = true }));
        await DoneAsync(alice.PostAsJsonAsync($"{Acme}/follows", new { kind = "structure", targetId = "lungs" }));
        await DoneAsync(bob.PostAsJsonAsync($"{Acme}/follows", new { kind = "structure", targetId = "brain" }));
        await DoneAsync(eve.PostAsJsonAsync($"/api/workspaces/beta/notes/{Record}", new { text = "Secret" }));
        await DoneAsync(eve.PostAsJsonAsync("/api/workspaces/beta/views", new { name = "Secret", query = new { } }));

        using var response = await alice.GetAsync($"{Acme}/export");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/zip");
        response.Content.Headers.ContentDisposition!.FileName.Should().Be($"acme-{DateTime.UtcNow:yyyy-MM-dd}.zip");
        await using var zip = new ZipArchive(await response.Content.ReadAsStreamAsync());
        var files = zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open());
            return reader.ReadToEnd();
        });
        files.Keys.Should().Equal("README.txt", "records.csv", "notes.csv", "views.csv", "follows.csv");
        files.Keys.Skip(1).Should().OnlyContain(name => files["README.txt"].Contains(name));
        files.Values.Should().NotContain(text => text.Contains("Secret"));
        files["records.csv"].Should().StartWith("ID,Kind,Title,Date,Source,Link,Assigned to,Tags,Changed\r\n" + Record + ",ClinicalStudy,")
            .And.Contain($"/w/acme/d/{Record},,lymphoma; to call,");
        files["notes.csv"].Should().Contain($",{Record},\"'=1+1\nAsk about \"\"arm B\"\"\",Bob,");
        files["views.csv"].Should().Contain(",Hearts,\"{").And.Contain(",Bob,");
        files["follows.csv"].Should().Contain(",structure,heart,Heart,Team,").And.Contain(",structure,lungs,Lungs,You,").And.NotContain("brain");
    }

    [PostgresFact]
    public async Task OnlyOwnersAndAdminsWhoAreSignedInGetIt()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var alice = await factory.SignInAsync("Alice", ClaimWorkspace.Team("owner"));
        var bob = await factory.SignInAsync("Bob", ClaimWorkspace.Team("member"));
        var eve = await factory.SignInAsync("Eve", ClaimWorkspace.Team("owner", "beta"));

        (await bob.GetAsync($"{Acme}/export")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await eve.GetAsync($"{Acme}/export")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.GetAsync("/api/workspaces/alice/export")).StatusCode.Should().Be(HttpStatusCode.OK, "a Personal workspace has nothing yet and is still exported");
    }

    private static async Task DoneAsync(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
    }
}
