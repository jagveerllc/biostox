using Biostox.Application.Explore;
using Biostox.Application.Explore.Names;
using Biostox.Application.Markets;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Follows;

/// <summary>
/// Follows, New markers and saved views. Every read and write names the workspace (and for personal rows the
/// person), so a row is only ever found through its own workspace. Workspace checks are the handlers'.
/// </summary>
public interface IFollowStore
{
    /// <summary>What New matches for the person in the workspace: their own follows and the team's, newest first. With no person, the team's only.</summary>
    Task<IReadOnlyList<Follow>> FollowsAsync(Guid workspaceId, Guid? userId, CancellationToken cancellationToken);

    /// <summary>
    /// Adds follows to a person's list, or with no person to the team's, and returns them in the same order, each target
    /// already on it as the follow that is there. Adds none and throws <see cref="FollowLimitException"/> when that would
    /// pass <see cref="Follow.MaxPerList"/>.
    /// </summary>
    Task<IReadOnlyList<Follow>> AddFollowsAsync(Guid workspaceId, Guid? userId, IReadOnlyList<Follow> follows,
        CancellationToken cancellationToken);

    /// <summary>Removes a follow from the person's list, or with no person from the team's. False when it isn't there.</summary>
    Task<bool> RemoveFollowAsync(Guid workspaceId, Guid? userId, Guid id, CancellationToken cancellationToken);

    Task<DateTimeOffset?> SeenUpToAsync(Guid workspaceId, Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Moves the person's marker to <paramref name="upTo"/>, or to the newest stored <c>FirstSeenAt</c> if that is
    /// earlier (<paramref name="now"/> while there is none), when that is later than the marker, atomically; returns
    /// the stored value. First-seen times follow commit order, so the marker never passes developments still being
    /// written.
    /// </summary>
    Task<DateTimeOffset> AdvanceSeenAsync(Guid workspaceId, Guid userId, DateTimeOffset upTo, DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>Last committed arrival or change, captured before reading the queue.</summary>
    Task<DateTimeOffset?> WatermarkAsync(CancellationToken cancellationToken);

    /// <summary>Review one existing revision without advancing the aggregate marker.</summary>
    Task<bool> ReviewAsync(Guid workspaceId, Guid userId, string id, bool isChange, DateTimeOffset upTo,
        CancellationToken cancellationToken);

    /// <summary>The workspace's saved views, by name.</summary>
    Task<IReadOnlyList<SavedView>> ViewsAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>The workspace's saved view with this id (tracked, for an update), or null.</summary>
    Task<SavedView?> ViewAsync(Guid workspaceId, Guid id, CancellationToken cancellationToken);

    /// <summary>Throws <see cref="ViewNameTakenException"/> or <see cref="ViewLimitException"/>.</summary>
    Task AddViewAsync(SavedView view, CancellationToken cancellationToken);

    /// <summary>Saves the changed view and renames the follows of it. Throws <see cref="ViewNameTakenException"/>.</summary>
    Task UpdateViewAsync(SavedView view, CancellationToken cancellationToken);

    /// <summary>Deletes the view and everyone's follows of it.</summary>
    Task DeleteViewAsync(SavedView view, CancellationToken cancellationToken);

    /// <summary>
    /// What the stored subjects, companies (by symbol) or developments with these ids are to follow, as
    /// <paramref name="kind"/> says: for the id of a name that means another subject, that subject. An id that isn't
    /// stored is left out.
    /// </summary>
    Task<IReadOnlyDictionary<string, FollowSuggestion>> TargetsAsync(string kind, IReadOnlyCollection<string> ids, CancellationToken cancellationToken);

    /// <summary>The drugs and conditions that these names mean, by <see cref="SubjectNameKey"/>, for names that no record may have yet.</summary>
    Task<ILookup<string, FollowSuggestion>> KnownNamesAsync(IReadOnlyCollection<string> keys, CancellationToken cancellationToken);

    /// <summary>Every listed company.</summary>
    Task<IReadOnlyList<Issuer>> IssuersAsync(CancellationToken cancellationToken);

    /// <summary>
    /// For each name, up to <paramref name="take"/> companies and subjects whose name contains it or nearly does, the ones
    /// with the most records first.
    /// </summary>
    Task<ILookup<string, FollowSuggestion>> ClosestAsync(IReadOnlyCollection<string> names, int take, CancellationToken cancellationToken);
}

/// <summary>
/// One follow as New matches it: <see cref="View"/> holds a saved view's filters (without its time window) for a
/// <c>view</c> follow and is null for the others.
/// </summary>
public sealed record FeedFollow(Guid Id, string Kind, string TargetId, ExploreCriteria? View = null);

/// <summary>
/// Developments first seen after <see cref="After"/> (and, when set, at or before <see cref="UpTo"/>; changes the same
/// by their time) that match any of <see cref="Follows"/>. Each read examines at most <see cref="ScanLimit"/>
/// developments of that window, newest first, so its cost doesn't grow with the window's length.
/// </summary>
public sealed record FeedCriteria(DateTimeOffset After, IReadOnlyList<FeedFollow> Follows, int ScanLimit = NewFeed.ScanLimit,
    DateTimeOffset? UpTo = null)
{
    /// <summary>Set only for a person's New page and badge. Feeds have independent windows.</summary>
    public FeedReviewer? Reviewer { get; init; }
    public FeedPosition? ChangeAfter { get; init; }
}

public sealed record FeedReviewer(Guid WorkspaceId, Guid UserId);
public sealed record ChangePage(IReadOnlyList<FeedChange> Changes, FeedPosition? Next);

/// <summary>A New entry: the Explore card, when it was first seen, and the follows it matches.</summary>
public sealed record FeedItem(ExploreCard Card, DateTimeOffset FirstSeenAt, IReadOnlyList<Guid> FollowIds);

/// <summary>
/// A development whose tracked facts changed in New's window and that matches a follow (or is watched): the card,
/// its newest change's time, the follows it matches, and its changes in the window, newest first.
/// </summary>
public sealed record FeedChange(ExploreCard Card, DateTimeOffset LatestAt, IReadOnlyList<Guid> FollowIds,
    IReadOnlyList<DevelopmentChangeView> Changes);

/// <summary>
/// A page of New. <see cref="Next"/> is where the next page starts, null at the window's end: after the last item
/// when more match, or after the last development examined when the scan limit ran out first, so a page can hold
/// fewer items than asked for (even none) and still have a next one.
/// </summary>
public sealed record FeedPage(IReadOnlyList<FeedItem> Items, FeedPosition? Next);

/// <summary>
/// The matching developments, and how many match each follow (follows with none are left out). When the window
/// holds more developments than the scan limit, the counts cover only those first seen from <see cref="CountedFrom"/>
/// on (the newest the limit allows), so more may match; otherwise <see cref="CountedFrom"/> is null and they are
/// exact.
/// </summary>
public sealed record FeedCounts(int Total, IReadOnlyDictionary<Guid, int> ByFollow, DateTimeOffset? CountedFrom = null);

/// <summary>A position in New's order (<c>FirstSeenAt desc, Id asc</c>).</summary>
public sealed record FeedPosition(DateTimeOffset FirstSeenAt, string Id);

/// <summary>
/// New's read side over the development store: matching is SQL over the <c>FirstSeenAt</c> window and the indexed
/// facet keys, subject links and Explore filters; nothing is matched in memory.
/// </summary>
public interface IFeedReader
{
    Task<ChangePage> ChangePageAsync(FeedCriteria criteria, int take, CancellationToken cancellationToken);

    Task<FeedPage> PageAsync(FeedCriteria criteria, FeedPosition? after, int take, CancellationToken cancellationToken);

    Task<FeedCounts> CountsAsync(FeedCriteria criteria, CancellationToken cancellationToken);

    /// <summary>
    /// The number of matching developments among the newest the scan limit allows, counting no further than
    /// <paramref name="cap"/>.
    /// </summary>
    Task<int> CountAsync(FeedCriteria criteria, int cap, CancellationToken cancellationToken);

    /// <summary>
    /// Developments with tracked changes detected after the window start that match a follow or are watched (a
    /// <c>development</c> follow), most recently changed first, at most <paramref name="take"/>. Like the rest of New,
    /// it examines at most <see cref="FeedCriteria.ScanLimit"/> changes, the newest.
    /// </summary>
    Task<IReadOnlyList<FeedChange>> ChangesAsync(FeedCriteria criteria, int take, CancellationToken cancellationToken);

    /// <summary>How many developments <see cref="ChangesAsync"/> would list, counting no further than <paramref name="cap"/>.</summary>
    Task<int> ChangedCountAsync(FeedCriteria criteria, int cap, CancellationToken cancellationToken);

    /// <summary>
    /// Readouts: the clinical studies of <see cref="ReadoutQuery.List"/> from <see cref="ReadoutQuery.From"/> (a
    /// month-only date in its month counts) to <see cref="ReadoutQuery.Until"/>, what is due soonest first and what has
    /// passed newest first, then by id; within <see cref="ReadoutQuery.Filters"/> (without their time window and kinds),
    /// and matching one of <see cref="ReadoutQuery.Follows"/> (or watched) when set. A page of them.
    /// </summary>
    Task<ReadoutPage> ReadoutsAsync(ReadoutQuery query, CancellationToken cancellationToken);
}

/// <summary>
/// Where a study is on its way to a readout, or the FDA's dates. A study's date is its primary completion, the usual moment
/// results are read out, else its completion.
/// </summary>
public enum ReadoutList
{
    /// <summary>Under way, and its date is ahead.</summary>
    Upcoming,

    /// <summary>Under way, though its estimated date has passed: the sponsor hasn't moved the date or said that it was reached.</summary>
    Overdue,

    /// <summary>It reached its date, and the registry has no results.</summary>
    AwaitingResults,

    /// <summary>Terminated, suspended or withdrawn while Biostox was watching.</summary>
    Stopped,

    /// <summary>
    /// Ahead, when the FDA is to decide on an application or its advisory committee meets: records of their own, to which no
    /// study filter applies.
    /// </summary>
    FdaDates
}

/// <summary>What <see cref="IFeedReader.ReadoutsAsync"/> reads. Null <see cref="Follows"/>: every study, followed or not.</summary>
public sealed record ReadoutQuery(ReadoutList List, DateOnly From, DateOnly Until, ExploreCriteria Filters,
    IReadOnlyList<FeedFollow>? Follows, int? Limit = null, string? Cursor = null);

/// <summary>A page of readouts and how many there are in all.</summary>
public sealed record ReadoutPage(int Total, IReadOnlyList<ReadoutRow> Rows, string? NextCursor);

/// <summary>
/// A study or an FDA date, its companies, and the follows it matches. <see cref="StoppedAt"/>, in <see cref="ReadoutList.Stopped"/> only,
/// is when Biostox saw that it had stopped.
/// </summary>
public sealed record ReadoutRow(FactRecord Record, IReadOnlyList<string> Companies, IReadOnlyList<Guid> FollowIds, DateTimeOffset? StoppedAt = null);

