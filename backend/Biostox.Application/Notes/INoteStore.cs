using Biostox.Domain.Intelligence;
using Biostox.Domain.Notes;
using Jagveer.Platform.Contracts;

namespace Biostox.Application.Notes;

/// <summary>What workspaces keep about records (Intelligence context). Workspace checks are the handlers'.</summary>
public interface INoteStore
{
    /// <summary>The record's card with its notes, oldest first. An empty one when it has none, and null when there is no such record.</summary>
    Task<RecordCard?> CardAsync(Guid workspaceId, string developmentId, CancellationToken cancellationToken);

    /// <summary>Changes the record's card while nobody else can, and removes it when nothing is left on it. 404 for a record that isn't there.</summary>
    Task<RecordCard> ChangeAsync(Guid workspaceId, string developmentId, Action<RecordCard> change, CancellationToken cancellationToken);

    /// <summary>The workspace's cards, the one that changed last first.</summary>
    Task<NotedRecords> ListAsync(Guid workspaceId, Guid? assigneeId, string? tag, string? cursor, int? limit, CancellationToken cancellationToken);

    /// <summary>Every record that the workspace keeps something about, the one that changed last first. For its export.</summary>
    IAsyncEnumerable<KeptRecord> RecordsAsync(Guid workspaceId);

    /// <summary>Every note in the workspace, oldest first.</summary>
    IAsyncEnumerable<RecordNote> NotesAsync(Guid workspaceId);

    /// <summary>Everybody who has a record assigned or wrote a note.</summary>
    Task<IReadOnlyList<Guid>> PeopleAsync(Guid workspaceId, CancellationToken cancellationToken);
}

/// <param name="Tags">Every tag in the workspace and how many records have it, the most used first.</param>
/// <param name="Assignees">Everybody who has a record assigned.</param>
public sealed record NotedRecords(ListPage<NotedRecordRow> Page, IReadOnlyList<TagCount> Tags, IReadOnlyList<Guid> Assignees);

public sealed record TagCount(string Tag, int Count);

/// <param name="Last">The newest note.</param>
public sealed record NotedRecordRow(string Id, DevelopmentKind Kind, string Title, DateOnly Date, RecordCard Card, int Notes, RecordNote? Last);

/// <param name="Url">At its source.</param>
public sealed record KeptRecord(string Id, DevelopmentKind Kind, string Title, DateOnly Date, string Url, Guid? AssigneeId, IReadOnlyList<string> Tags,
    DateTimeOffset UpdatedAt);
