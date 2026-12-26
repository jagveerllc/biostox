using System.Security.Claims;
using System.Text.Json.Serialization;
using Biostox.Application.Notes;
using MediatR;

namespace Biostox.Api.Endpoints;

/// <summary>
/// What a workspace keeps about records, under <c>/api/workspaces/{slug}/notes</c>: who looks after one, its tags and its notes.
/// API keys and assistants don't see any of it.
/// </summary>
public static class NoteEndpoints
{
    public static void MapNoteEndpoints(this RouteGroupBuilder workspace)
    {
        var notes = workspace.MapGroup("/notes").WithTags("Notes");
        notes.MapGet("", List).WithName("ListNotedRecords").Produces<NotedRecordsResult>();
        notes.MapGet("/{id}", Get).WithName("GetRecordCard").Produces<RecordCardView>();
        notes.MapPut("/{id}/assignee", Assign).WithName("AssignRecord").Produces<RecordCardView>();
        notes.MapPost("/{id}/tags", AddTag).WithName("AddRecordTag").Produces<RecordCardView>();
        notes.MapDelete("/{id}/tags", RemoveTag).WithName("RemoveRecordTag").Produces<RecordCardView>();
        notes.MapPost("/{id}", Add).WithName("AddRecordNote").Produces<RecordCardView>(StatusCodes.Status201Created);
        notes.MapPut("/{id}/{noteId:guid}", Edit).WithName("EditRecordNote").Produces<RecordCardView>();
        notes.MapDelete("/{id}/{noteId:guid}", Remove).WithName("RemoveRecordNote").Produces<RecordCardView>();
    }

    private static async Task<IResult> List(string slug, string? assignee, string? tag, string? cursor, int? limit, ClaimsPrincipal user, IMediator mediator,
        CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ListNotedRecords(user.Sub(), slug, assignee, tag, cursor, limit), ct));

    private static async Task<IResult> Get(string slug, string id, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetRecordCard(user.Sub(), slug, id), ct));

    private static async Task<IResult> Assign(string slug, string id, AssigneeRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new AssignRecord(user.Sub(), slug, id, request.AssigneeId), ct));

    private static async Task<IResult> AddTag(string slug, string id, TagRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new AddRecordTag(user.Sub(), slug, id, request.Tag ?? ""), ct));

    private static async Task<IResult> RemoveTag(string slug, string id, string? tag, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new RemoveRecordTag(user.Sub(), slug, id, tag ?? ""), ct));

    private static async Task<IResult> Add(string slug, string id, NoteRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Created((string?)null, await mediator.Send(new AddRecordNote(user.Sub(), slug, id, request.Text ?? ""), ct));

    private static async Task<IResult> Edit(string slug, string id, Guid noteId, NoteRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new EditRecordNote(user.Sub(), slug, id, noteId, request.Text ?? ""), ct));

    private static async Task<IResult> Remove(string slug, string id, Guid noteId, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new RemoveRecordNote(user.Sub(), slug, id, noteId), ct));
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssigneeRequest(Guid? AssigneeId = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TagRequest(string? Tag = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record NoteRequest(string? Text = null);
