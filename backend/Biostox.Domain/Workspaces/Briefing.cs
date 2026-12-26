namespace Biostox.Domain.Workspaces;

/// <summary>
/// Where a workspace's briefings are: the last one that is done, and what a member wants to say in the next one
/// (docs/workspaces.md "Briefings"). What is posted and where stands in the workspace's channel.
/// </summary>
public sealed class Briefing
{
    public const int MaxCommentLength = 500;

    private Briefing() { } // For EF Core

    public Briefing(Guid workspaceId) => WorkspaceId = workspaceId;

    public Guid WorkspaceId { get; private set; }

    /// <summary>The last day whose briefing was posted, or had nothing to say.</summary>
    public DateOnly? DoneOn { get; private set; }

    public string? Comment { get; private set; }

    /// <summary>Who wrote the comment.</summary>
    public Guid? CommentBy { get; private set; }

    /// <summary>One comment for the next briefing. It replaces the one there is, and an empty one takes it away.</summary>
    public void Say(Guid userId, string? text)
    {
        text = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (text?.Length > MaxCommentLength)
            throw new RuleException(400, $"A comment has at most {MaxCommentLength} characters.");
        Comment = text;
        CommentBy = text is null ? null : userId;
    }

    /// <summary>The comment waits for the next one when nothing was posted.</summary>
    public void Done(DateOnly day, bool posted)
    {
        DoneOn = day;
        if (posted)
            (Comment, CommentBy) = (null, null);
    }
}
