namespace Biostox.Domain.Follows;

/// <summary>
/// One personal, workspace-scoped exception to the New marker. Arrival and change are distinct entries.
/// For a change, the inclusive timestamp covers only the revisions already reviewed.
/// </summary>
public sealed class FeedReview
{
    private FeedReview()
    {
    }

    public Guid WorkspaceId { get; private set; }
    public Guid UserId { get; private set; }
    public string DevelopmentId { get; private set; } = "";
    public bool IsChange { get; private set; }
    public DateTimeOffset ReviewedThrough { get; private set; }
}
