namespace Biostox.Domain.Follows;

/// <summary>
/// How far a person has read New in one workspace: developments first seen after <see cref="SeenUpTo"/> are new.
/// It never moves backwards (the store advances it with one atomic upsert).
/// </summary>
public sealed class FeedMarker
{
    private FeedMarker()
    {
    }

    public Guid WorkspaceId { get; private set; }
    public Guid UserId { get; private set; }
    public DateTimeOffset SeenUpTo { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
}
