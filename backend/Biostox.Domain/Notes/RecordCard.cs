using System.Text.RegularExpressions;

namespace Biostox.Domain.Notes;

/// <summary>
/// What a workspace keeps about one record: who it is assigned to, its tags and what members noted. It is there while it
/// says something. Nobody outside the workspace sees it.
/// </summary>
public sealed partial class RecordCard
{
    /// <summary>At most this many records with notes in a workspace.</summary>
    public const int MaxPerWorkspace = 10_000;

    public const int MaxNotes = 100;
    public const int MaxTags = 10;
    public const int MaxTagLength = 40;

    private readonly List<RecordNote> _notes = [];

    private RecordCard() { } // For EF Core

    public RecordCard(Guid workspaceId, string developmentId, DateTimeOffset now) =>
        (WorkspaceId, DevelopmentId, UpdatedAt) = (workspaceId, developmentId, now);

    public Guid WorkspaceId { get; private set; }
    public string DevelopmentId { get; private set; } = "";
    public Guid? AssigneeId { get; private set; }

    /// <summary>In lower case, so that a tag is the same on every record.</summary>
    public List<string> Tags { get; private set; } = [];

    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyList<RecordNote> Notes => _notes;

    public bool IsEmpty => AssigneeId is null && Tags.Count == 0 && _notes.Count == 0;

    /// <param name="userId">Null for nobody.</param>
    public void Assign(Guid? userId, DateTimeOffset now) => (AssigneeId, UpdatedAt) = (userId, now);

    public void AddTag(string tag, DateTimeOffset now)
    {
        var clean = CleanTag(tag);
        if (clean.Length is 0 or > MaxTagLength)
            throw new RuleException(400, $"A tag has 1 to {MaxTagLength} characters.");
        if (Tags.Contains(clean))
            return;
        if (Tags.Count >= MaxTags)
            throw new RuleException(409, $"A record has at most {MaxTags} tags. Remove one first.");
        (Tags, UpdatedAt) = ([.. Tags, clean], now);
    }

    public void RemoveTag(string tag, DateTimeOffset now)
    {
        var clean = CleanTag(tag);
        if (Tags.Contains(clean))
            (Tags, UpdatedAt) = (Tags.Where(t => t != clean).ToList(), now);
    }

    public void AddNote(Guid authorId, string text, DateTimeOffset now)
    {
        if (_notes.Count >= MaxNotes)
            throw new RuleException(409, $"A record holds at most {MaxNotes} notes. Remove one first.");
        _notes.Add(new RecordNote(this, authorId, text, now));
        UpdatedAt = now;
    }

    /// <summary>Only who wrote a note changes what it says.</summary>
    public void EditNote(Guid id, Guid userId, string text, DateTimeOffset now)
    {
        var note = Note(id);
        if (note.AuthorId != userId)
            throw new RuleException(403, "Only the person who wrote a note can change it.");
        note.Edit(text, now);
        UpdatedAt = now;
    }

    /// <param name="any">Owners and Admins remove anybody's.</param>
    public void RemoveNote(Guid id, Guid userId, bool any, DateTimeOffset now)
    {
        var note = Note(id);
        if (note.AuthorId != userId && !any)
            throw new RuleException(403, "Only the person who wrote a note, Admins and Owners can remove it.");
        _notes.Remove(note);
        UpdatedAt = now;
    }

    /// <summary>Lower case, without the sign in front, each run of whitespace as one space.</summary>
    public static string CleanTag(string tag) => Whitespace().Replace(tag.Trim().TrimStart('#').Trim(), " ").ToLowerInvariant();

    private RecordNote Note(Guid id) => _notes.Find(n => n.Id == id) ?? throw new RuleException(404, "Note not found");

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

public sealed class RecordNote
{
    public const int MaxLength = 4000;

    private RecordNote() { } // For EF Core

    internal RecordNote(RecordCard card, Guid authorId, string text, DateTimeOffset now)
    {
        Id = Guid.NewGuid();
        (WorkspaceId, DevelopmentId) = (card.WorkspaceId, card.DevelopmentId);
        (AuthorId, CreatedAt, Text) = (authorId, now, Checked(text));
    }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public string DevelopmentId { get; private set; } = "";

    /// <summary><see cref="Guid.Empty"/> once their account is erased.</summary>
    public Guid AuthorId { get; private set; }

    public string Text { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? EditedAt { get; private set; }

    internal void Edit(string text, DateTimeOffset now) => (Text, EditedAt) = (Checked(text), now);

    private static string Checked(string text) => text.Trim() is { Length: > 0 and <= MaxLength } clean
        ? clean
        : throw new RuleException(400, $"A note has 1 to {MaxLength} characters.");
}
