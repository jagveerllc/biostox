using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Biostox.Application.Notes;
using Biostox.Application.Workspaces;
using Biostox.Domain.Notes;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Xunit;

namespace Biostox.Tests.Notes;

/// <summary>What a workspace keeps about records, over HTTP: who may change what, and that no other workspace sees it.</summary>
public sealed class NotesApiTests
{
    private const string Record = "ctg-nct07911553";
    private const string Notes = "/api/workspaces/acme/notes";

    [PostgresFact]
    public async Task ATeamAssignsTagsAndNotes_WhileViewersRead_AndOnlyTheAuthorEdits()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var alice = await factory.SignInAsync("Alice", ClaimWorkspace.Team("owner"));
        var bob = await factory.SignInAsync("Bob", ClaimWorkspace.Team("member"));
        var carol = await factory.SignInAsync("Carol", ClaimWorkspace.Team("viewer"));

        var empty = await ReadAsync<RecordCardView>(await bob.GetAsync($"{Notes}/{Record}"));
        empty.Should().BeEquivalentTo(new { Id = Record, Assignee = (Person?)null, Tags = Array.Empty<string>(), Notes = Array.Empty<NoteView>() });
        empty.People.Select(p => p.Name).Should().Equal("Alice", "Bob", "Carol");
        (await ReadAsync<NotedRecordsResult>(await bob.GetAsync(Notes))).Items.Should().BeEmpty("reading a record keeps nothing");

        var noted = await ReadAsync<RecordCardView>(await bob.PostAsJsonAsync($"{Notes}/{Record}", new { text = "  Ask the sponsor\nabout arm B. " }), HttpStatusCode.Created);
        var note = noted.Notes.Should().ContainSingle().Subject;
        note.Should().BeEquivalentTo(new { Text = "Ask the sponsor\nabout arm B.", CanEdit = true, CanRemove = true, EditedAt = (DateTimeOffset?)null });
        note.By.Name.Should().Be("Bob");
        var carolId = empty.People.Single(p => p.Name == "Carol").Id;
        // Two people change it at the same time, each from what their page loaded: nothing of either is undone.
        foreach (var answer in await Task.WhenAll(
                     alice.PutAsJsonAsync($"{Notes}/{Record}/assignee", new { assigneeId = carolId }),
                     bob.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = "#Lymphoma " }),
                     alice.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = "lymphoma" })))
            answer.StatusCode.Should().Be(HttpStatusCode.OK);
        var assigned = await ReadAsync<RecordCardView>(await alice.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = "to  call" }));
        assigned.Assignee!.Name.Should().Be("Carol");
        assigned.Tags.Should().Equal("lymphoma", "to call");

        // A Viewer reads it all and changes nothing.
        var seen = await ReadAsync<RecordCardView>(await carol.GetAsync($"{Notes}/{Record}"));
        seen.People.Should().BeEmpty();
        seen.Notes.Should().ContainSingle().Which.Should().BeEquivalentTo(new { CanEdit = false, CanRemove = false });
        foreach (var refused in new[]
                 {
                     await carol.PostAsJsonAsync($"{Notes}/{Record}", new { text = "Me too" }),
                     await carol.PutAsJsonAsync($"{Notes}/{Record}/assignee", new { assigneeId = carolId }),
                     await carol.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = "x" }),
                     await carol.DeleteAsync($"{Notes}/{Record}/tags?tag=lymphoma"),
                     await carol.DeleteAsync($"{Notes}/{Record}/{note.Id}"),
                     await alice.PutAsJsonAsync($"{Notes}/{Record}/{note.Id}", new { text = "Not what Bob wrote" })
                 })
            refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var edited = await ReadAsync<RecordCardView>(await bob.PutAsJsonAsync($"{Notes}/{Record}/{note.Id}", new { text = "Arm B is closed." }));
        edited.Notes.Should().ContainSingle().Which.EditedAt.Should().NotBeNull();

        var list = await ReadAsync<NotedRecordsResult>(await carol.GetAsync($"{Notes}?assignee=me&tag=Lymphoma"));
        list.Items.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Id = Record, Notes = 1 });
        list.Items[0].Last!.Should().BeEquivalentTo(new { Text = "Arm B is closed." });
        list.Tags.Should().Equal(new TagCount("lymphoma", 1), new TagCount("to call", 1));
        list.Assignees.Select(p => p.Name).Should().Equal("Carol");
        (await ReadAsync<NotedRecordsResult>(await bob.GetAsync($"{Notes}?assignee=me"))).Items.Should().BeEmpty();
        (await ReadAsync<NotedRecordsResult>(await bob.GetAsync($"{Notes}?tag=oncology"))).Items.Should().BeEmpty();

        // An Owner removes anybody's note. With nothing left on it, the record leaves the list.
        (await ReadAsync<RecordCardView>(await alice.DeleteAsync($"{Notes}/{Record}/{note.Id}"))).Notes.Should().BeEmpty();
        (await ReadAsync<NotedRecordsResult>(await bob.GetAsync(Notes))).Items.Should().ContainSingle();
        await ReadAsync<RecordCardView>(await bob.PutAsJsonAsync($"{Notes}/{Record}/assignee", new { assigneeId = (Guid?)null }));
        (await ReadAsync<RecordCardView>(await bob.DeleteAsync($"{Notes}/{Record}/tags?tag=To%20call"))).Tags.Should().Equal("lymphoma");
        (await ReadAsync<RecordCardView>(await bob.DeleteAsync($"{Notes}/{Record}/tags?tag=gone"))).Tags.Should().Equal("lymphoma");
        await ReadAsync<RecordCardView>(await bob.DeleteAsync($"{Notes}/{Record}/tags?tag=lymphoma"));
        (await ReadAsync<NotedRecordsResult>(await bob.GetAsync(Notes))).Items.Should().BeEmpty();
        (await database.ScalarAsync("""SELECT count(*) FROM "RecordCards" """)).Should().Be(0);
    }

    [PostgresFact]
    public async Task TwoNewRecordsShareTheLastSlot_AndEditsAndEmptyChangesStillWorkAtTheLimit()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var alice = await factory.SignInAsync("Alice", ClaimWorkspace.Team("owner"));
        await ReadAsync<RecordCardView>(await alice.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = "existing" }));
        // One existing card and MaxPerWorkspace - 2 synthetic cards leave just one place for the first two records.
        await database.ExecuteAsync($$"""
            WITH records AS (
                INSERT INTO "Developments" ("Id", "Kind", "Title", "Summary", "Url", "Publisher", "SourceKey", "NativeId",
                    "EventDate", "FirstSeenAt", "ChangedAt", "ContentHash", "Facts", "Domains", "EvidenceText", "EvidenceKind",
                    "EvidenceLocator", "License", "ClassificationRevision", "StructureIds", "Companies", "PlaceCount", "CellKeys", "FacetKeys", "SubjectText")
                SELECT 'card-' || n, 'ClinicalStudy', 'Example', '', '', '', 'test', n::text,
                    current_date, now(), now(), '', '{}', '{}', '', '', '', '', 1, '{}', '{}', 0, '{}', '{}', ''
                FROM generate_series(1, {{RecordCard.MaxPerWorkspace}}) n
                RETURNING "Id"
            )
            INSERT INTO "RecordCards" ("WorkspaceId", "DevelopmentId", "Tags", "UpdatedAt")
            SELECT c."WorkspaceId", r."Id", ARRAY['existing'], now() FROM records r CROSS JOIN "RecordCards" c
            WHERE r."Id" NOT IN ('card-1', 'card-2')
            """);

        var answers = await Task.WhenAll(
            alice.PostAsJsonAsync($"{Notes}/card-1/tags", new { tag = "first" }),
            alice.PostAsJsonAsync($"{Notes}/card-2/tags", new { tag = "second" }));
        answers.Select(a => a.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        var refused = answers[0].StatusCode == HttpStatusCode.Conflict ? "card-1" : "card-2";
        await ReadAsync<RecordCardView>(await alice.DeleteAsync($"{Notes}/{refused}/tags?tag=absent"));
        await ReadAsync<RecordCardView>(await alice.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = "second" }));
        (await database.ScalarAsync("""SELECT count(*) FROM "RecordCards" """)).Should().Be(RecordCard.MaxPerWorkspace);
    }

    [PostgresFact]
    public async Task NobodyElseSeesThem_AndWhatIsntThereIsNotFound()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var alice = await factory.SignInAsync("Alice", ClaimWorkspace.Team("owner"));
        var eve = await factory.SignInAsync("Eve", ClaimWorkspace.Team("owner", "beta"));
        var note = (await ReadAsync<RecordCardView>(await alice.PostAsJsonAsync($"{Notes}/{Record}", new { text = "Ours" }), HttpStatusCode.Created)).Notes[0];

        (await eve.GetAsync($"{Notes}/{Record}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await eve.GetAsync(Notes)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        const string beta = "/api/workspaces/beta/notes";
        (await ReadAsync<RecordCardView>(await eve.GetAsync($"{beta}/{Record}"))).Notes.Should().BeEmpty();
        (await eve.DeleteAsync($"{beta}/{Record}/{note.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await database.ScalarAsync("""SELECT count(*) FROM "RecordCards" """)).Should().Be(1, "a refused change leaves no card behind");

        (await alice.GetAsync($"{Notes}/ctg-nct00000000")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.PostAsJsonAsync($"{Notes}/ctg-nct00000000", new { text = "Hello" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        foreach (var refused in new[]
                 {
                     await alice.PutAsJsonAsync($"{Notes}/{Record}/assignee", new { assigneeId = Guid.NewGuid() }),
                     await alice.PostAsJsonAsync($"{Notes}/{Record}", new { text = "   " }),
                     await alice.PostAsJsonAsync($"{Notes}/{Record}", new { text = new string('x', RecordNote.MaxLength + 1) }),
                     await alice.PostAsJsonAsync($"{Notes}/{Record}", new { text = "bad\u0000" }),
                     await alice.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = " # " }),
                     await alice.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = "bad\u0000" }),
                     await alice.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = new string('x', RecordCard.MaxTagLength + 1) }),
                     await alice.DeleteAsync($"{Notes}/{Record}/tags"),
                     await alice.GetAsync($"{Notes}?assignee=bob")
                 })
            refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        for (var i = 0; i < RecordCard.MaxTags; i++)
            await ReadAsync<RecordCardView>(await alice.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = $"tag {i}" }));
        (await alice.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = "one more" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        await ReadAsync<RecordCardView>(await alice.PostAsJsonAsync($"{Notes}/{Record}/tags", new { tag = "tag 3" }));
    }

    [PostgresFact]
    public async Task TheListGoesOnFromWhereItEnded_AlsoWhenARecordMovedUp()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var alice = await factory.SignInAsync("Alice", ClaimWorkspace.Team("owner"));
        var records = (await ReadAsync<JsonElement>(await alice.PostAsJsonAsync("/api/workspaces/acme/explore/query", new { since = "all", limit = 4 })))
            .GetProperty("items").EnumerateArray().Select(r => r.GetProperty("id").GetString()!).ToArray();
        foreach (var id in records)
            await ReadAsync<RecordCardView>(await alice.PostAsJsonAsync($"{Notes}/{id}/tags", new { tag = "read" }));

        var first = await ReadAsync<NotedRecordsResult>(await alice.GetAsync($"{Notes}?limit=2"));
        first.Items.Select(r => r.Id).Should().Equal(records[3], records[2]);
        await ReadAsync<RecordCardView>(await alice.PostAsJsonAsync($"{Notes}/{records[0]}", new { text = "Now the newest" }), HttpStatusCode.Created);
        var second = await ReadAsync<NotedRecordsResult>(await alice.GetAsync($"{Notes}?limit=2&cursor={first.NextCursor}"));
        second.Items.Select(r => r.Id).Should().Equal([records[1]], "nothing shows twice");
        second.NextCursor.Should().BeNull();
    }

    [PostgresFact]
    public async Task NotesWrittenAtTheSameTime_AreAllKept()
    {
        await using var database = TemporaryDatabase.Create();
        await using var factory = new BiostoxApiFactory(database: database);
        var alice = await factory.SignInAsync("Alice", ClaimWorkspace.Team("owner"));

        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => alice.PostAsJsonAsync($"{Notes}/{Record}", new { text = $"Note {i}" })));

        answers.Should().OnlyContain(a => a.StatusCode == HttpStatusCode.Created);
        (await ReadAsync<RecordCardView>(await alice.GetAsync($"{Notes}/{Record}"))).Notes.Should().HaveCount(6);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, body);
        return JsonSerializer.Deserialize<T>(body, Web)!;
    }

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
}
