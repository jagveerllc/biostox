using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Notes;
using FluentValidation;
using Jagveer.Platform.Contracts;
using MediatR;

namespace Biostox.Application.Notes;

/// <summary>
/// The records that somebody in the workspace assigned, tagged or noted something about, the one that changed last first.
/// </summary>
/// <param name="Assignee">A person's ID, or <c>me</c>.</param>
public sealed record ListNotedRecords(string Sub, string Slug, string? Assignee, string? Tag, string? Cursor, int? Limit)
    : IRequest<NotedRecordsResult>
{
    public const string Me = "me";
}

public sealed record NotedRecordsResult(IReadOnlyList<NotedRecord> Items, string? NextCursor, IReadOnlyList<TagCount> Tags, IReadOnlyList<Person> Assignees);

/// <param name="Notes">How many notes it has.</param>
public sealed record NotedRecord(
    string Id, DevelopmentKind Kind, string Title, DateOnly Date, Person? Assignee, IReadOnlyList<string> Tags, int Notes, NoteExcerpt? Last, DateTimeOffset UpdatedAt);

/// <summary>The start of the newest note.</summary>
public sealed record NoteExcerpt(string Text, Person By, DateTimeOffset CreatedAt)
{
    public const int MaxLength = 280;
}

public sealed class ListNotedRecordsValidator : AbstractValidator<ListNotedRecords>
{
    public ListNotedRecordsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Assignee).Must(a => a is null or ListNotedRecords.Me || Guid.TryParse(a, out _)).WithMessage("assignee is a person's ID or me.");
        RuleFor(q => q.Tag).MaximumLength(200);
    }
}

public sealed class ListNotedRecordsHandler(WorkspaceAccess access, IWorkspaceStore people, INoteStore notes)
    : IRequestHandler<ListNotedRecords, NotedRecordsResult>
{
    public async Task<NotedRecordsResult> Handle(ListNotedRecords request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        Guid? assignee = request.Assignee switch { null => null, ListNotedRecords.Me => caller.User.Id, var id => Guid.Parse(id) };
        var tag = string.IsNullOrWhiteSpace(request.Tag) ? null : RecordCard.CleanTag(request.Tag);
        var found = await notes.ListAsync(caller.Workspace.Id, assignee, tag, request.Cursor, request.Limit, cancellationToken);
        var names = await people.NamesAsync([.. found.Assignees, .. found.Page.Items.Select(r => r.Last?.AuthorId).OfType<Guid>()], cancellationToken);
        return new NotedRecordsResult(found.Page.Items.Select(row => new NotedRecord(row.Id, row.Kind, row.Title, row.Date,
                row.Card.AssigneeId is { } id ? Person.Of(id, names) : null, row.Card.Tags, row.Notes,
                row.Last is { } last ? new NoteExcerpt(StoredText.Cut(last.Text, NoteExcerpt.MaxLength, ellipsis: true), Person.Of(last.AuthorId, names), last.CreatedAt) : null,
                row.Card.UpdatedAt)).ToList(),
            found.Page.NextCursor, found.Tags,
            found.Assignees.Select(a => Person.Of(a, names)).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList());
    }
}
