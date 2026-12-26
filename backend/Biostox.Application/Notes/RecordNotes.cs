using Biostox.Application.Common;
using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Notes;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Notes;

/// <summary>What the workspace keeps about a record.</summary>
/// <param name="People">Who it can be assigned to: the members who have opened Biostox. Empty for a Viewer, who can't assign.</param>
public sealed record RecordCardView(string Id, Person? Assignee, IReadOnlyList<string> Tags, IReadOnlyList<NoteView> Notes, IReadOnlyList<Person> People);

/// <param name="EditedAt">When it was last changed, if it was.</param>
public sealed record NoteView(Guid Id, string Text, Person By, DateTimeOffset CreatedAt, DateTimeOffset? EditedAt, bool CanEdit, bool CanRemove);

public sealed record GetRecordCard(string Sub, string Slug, string Id) : IRequest<RecordCardView>, IRecordRequest;

/// <summary>Says who looks after a record: a member, or nobody.</summary>
public sealed record AssignRecord(string Sub, string Slug, string Id, Guid? AssigneeId) : IRequest<RecordCardView>, IRecordRequest;

/// <summary>Adds a tag. One that the record has already stays as it is.</summary>
public sealed record AddRecordTag(string Sub, string Slug, string Id, string Tag) : IRequest<RecordCardView>, ITagRequest;

/// <summary>Removes a tag, if the record has it.</summary>
public sealed record RemoveRecordTag(string Sub, string Slug, string Id, string Tag) : IRequest<RecordCardView>, ITagRequest;

public sealed record AddRecordNote(string Sub, string Slug, string Id, string Text) : IRequest<RecordCardView>, INoteRequest;

public sealed record EditRecordNote(string Sub, string Slug, string Id, Guid NoteId, string Text) : IRequest<RecordCardView>, INoteRequest;

public sealed record RemoveRecordNote(string Sub, string Slug, string Id, Guid NoteId) : IRequest<RecordCardView>, IRecordRequest;

public interface IRecordRequest
{
    string Slug { get; }
    string Id { get; }
}

public interface ITagRequest : IRecordRequest
{
    string Tag { get; }
}

public interface INoteRequest : IRecordRequest
{
    string Text { get; }
}

public abstract class RecordRequestValidator<T> : AbstractValidator<T> where T : IRecordRequest
{
    protected RecordRequestValidator()
    {
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
        RuleFor(c => c.Id).NotEmpty().MaximumLength(Development.MaxIdLength);
    }
}

public abstract class TagRequestValidator<T> : RecordRequestValidator<T> where T : ITagRequest
{
    protected TagRequestValidator() => RuleFor(c => c.Tag)
        .NotEmpty().WithMessage("Write a tag first.")
        .MaximumLength(200).WithMessage($"A tag has 1 to {RecordCard.MaxTagLength} characters.")
        .Must(t => t is null || UntrustedText.IsClean(t)).WithMessage("A tag can't contain control characters.");
}

public abstract class NoteRequestValidator<T> : RecordRequestValidator<T> where T : INoteRequest
{
    protected NoteRequestValidator() => RuleFor(c => c.Text)
        .NotEmpty().WithMessage("Write something first.")
        .MaximumLength(RecordNote.MaxLength).WithMessage($"A note has at most {RecordNote.MaxLength} characters.")
        .Must(t => t is null || UntrustedText.IsClean(t)).WithMessage("A note can't contain control characters.");
}

public sealed class GetRecordCardValidator : RecordRequestValidator<GetRecordCard>;

public sealed class AssignRecordValidator : RecordRequestValidator<AssignRecord>;

public sealed class AddRecordTagValidator : TagRequestValidator<AddRecordTag>;

public sealed class RemoveRecordTagValidator : TagRequestValidator<RemoveRecordTag>;

public sealed class AddRecordNoteValidator : NoteRequestValidator<AddRecordNote>;

public sealed class EditRecordNoteValidator : NoteRequestValidator<EditRecordNote>;

public sealed class RemoveRecordNoteValidator : RecordRequestValidator<RemoveRecordNote>;

public sealed class RecordNoteHandlers(WorkspaceAccess access, IWorkspaceStore people, INoteStore notes, TimeProvider clock)
    : IRequestHandler<GetRecordCard, RecordCardView>, IRequestHandler<AssignRecord, RecordCardView>, IRequestHandler<AddRecordTag, RecordCardView>,
        IRequestHandler<RemoveRecordTag, RecordCardView>, IRequestHandler<AddRecordNote, RecordCardView>, IRequestHandler<EditRecordNote, RecordCardView>,
        IRequestHandler<RemoveRecordNote, RecordCardView>
{
    public async Task<RecordCardView> Handle(GetRecordCard request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var card = await notes.CardAsync(caller.Workspace.Id, request.Id, cancellationToken) ?? throw new RuleException(404, "Development not found");
        return await ViewAsync(caller, card, cancellationToken);
    }

    public async Task<RecordCardView> Handle(AssignRecord request, CancellationToken cancellationToken)
    {
        var caller = await EditorAsync(request.Sub, request.Slug, cancellationToken);
        var members = await people.MemberIdsAsync(caller.Workspace.Id, cancellationToken);
        return await ChangeAsync(caller, request.Id, (card, now) =>
        {
            // Somebody who left keeps what they had until it is given to somebody else.
            if (request.AssigneeId is { } id && id != card.AssigneeId && !members.Contains(id))
                throw new RuleException(400, "A record can only be assigned to a member of this workspace.");
            card.Assign(request.AssigneeId, now);
        }, cancellationToken);
    }

    public async Task<RecordCardView> Handle(AddRecordTag request, CancellationToken cancellationToken)
    {
        var caller = await EditorAsync(request.Sub, request.Slug, cancellationToken);
        return await ChangeAsync(caller, request.Id, (card, now) => card.AddTag(request.Tag, now), cancellationToken);
    }

    public async Task<RecordCardView> Handle(RemoveRecordTag request, CancellationToken cancellationToken)
    {
        var caller = await EditorAsync(request.Sub, request.Slug, cancellationToken);
        return await ChangeAsync(caller, request.Id, (card, now) => card.RemoveTag(request.Tag, now), cancellationToken);
    }

    public async Task<RecordCardView> Handle(AddRecordNote request, CancellationToken cancellationToken)
    {
        var caller = await EditorAsync(request.Sub, request.Slug, cancellationToken);
        return await ChangeAsync(caller, request.Id, (card, now) => card.AddNote(caller.User.Id, request.Text, now), cancellationToken);
    }

    public async Task<RecordCardView> Handle(EditRecordNote request, CancellationToken cancellationToken)
    {
        var caller = await EditorAsync(request.Sub, request.Slug, cancellationToken);
        return await ChangeAsync(caller, request.Id, (card, now) => card.EditNote(request.NoteId, caller.User.Id, request.Text, now), cancellationToken);
    }

    public async Task<RecordCardView> Handle(RemoveRecordNote request, CancellationToken cancellationToken)
    {
        var caller = await EditorAsync(request.Sub, request.Slug, cancellationToken);
        return await ChangeAsync(caller, request.Id,
            (card, now) => card.RemoveNote(request.NoteId, caller.User.Id, caller.Role.Allows(WorkspacePermission.Manage), now), cancellationToken);
    }

    private Task<WorkspaceCaller> EditorAsync(string sub, string slug, CancellationToken cancellationToken) =>
        access.RequireAsync(sub, slug, WorkspacePermission.EditContent, cancellationToken);

    private async Task<RecordCardView> ChangeAsync(WorkspaceCaller caller, string id, Action<RecordCard, DateTimeOffset> change, CancellationToken cancellationToken) =>
        await ViewAsync(caller, await notes.ChangeAsync(caller.Workspace.Id, id, card => change(card, clock.GetUtcNow()), cancellationToken), cancellationToken);

    private async Task<RecordCardView> ViewAsync(WorkspaceCaller caller, RecordCard card, CancellationToken cancellationToken)
    {
        var (edits, manages) = (caller.Role.Allows(WorkspacePermission.EditContent), caller.Role.Allows(WorkspacePermission.Manage));
        var members = edits ? await people.MemberIdsAsync(caller.Workspace.Id, cancellationToken) : [];
        var names = await people.NamesAsync([.. members, .. card.Notes.Select(n => n.AuthorId), .. card.AssigneeId is { } a ? [a] : Array.Empty<Guid>()], cancellationToken);
        return new RecordCardView(card.DevelopmentId, card.AssigneeId is { } id ? Person.Of(id, names) : null, card.Tags,
            card.Notes.Select(n => new NoteView(n.Id, n.Text, Person.Of(n.AuthorId, names), n.CreatedAt, n.EditedAt,
                edits && n.AuthorId == caller.User.Id, edits && (manages || n.AuthorId == caller.User.Id))).ToList(),
            members.Select(m => Person.Of(m, names)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }
}
