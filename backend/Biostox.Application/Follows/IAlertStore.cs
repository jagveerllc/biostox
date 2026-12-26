using Biostox.Domain.Follows;

namespace Biostox.Application.Follows;

/// <summary>
/// Private feeds (Intelligence context). Every read and write by a person names the workspace and the
/// person; workspace checks are the handlers'.
/// </summary>
public interface IAlertStore
{
    /// <summary>The person's feeds in the workspace, newest first.</summary>
    Task<IReadOnlyList<AlertFeed>> FeedsAsync(Guid workspaceId, Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Adds the feed. Throws <see cref="FeedLimitException"/> when the person already has
    /// <see cref="AlertFeed.MaxPerPerson"/> here, and <see cref="FeedTargetException"/> when a view feed's view is gone
    /// (it holds the view's row until the feed is written, so a delete can't leave the feed behind).
    /// </summary>
    Task AddFeedAsync(AlertFeed feed, CancellationToken cancellationToken);

    /// <summary>Deletes the person's feed; false when they have no feed with that id in the workspace.</summary>
    Task<bool> RemoveFeedAsync(Guid workspaceId, Guid userId, Guid id, CancellationToken cancellationToken);

    /// <summary>The feed whose secret has this hash, untracked, or null.</summary>
    Task<AlertFeed?> FeedByHashAsync(string tokenHash, CancellationToken cancellationToken);

    /// <summary>Sets the feed's <c>LastReadAt</c> unless it was set less than <see cref="AlertFeed.LastReadResolution"/> ago.</summary>
    Task MarkFeedReadAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The source links of these developments, by id.</summary>
    Task<IReadOnlyDictionary<string, string>> SourceUrlsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken);
}
