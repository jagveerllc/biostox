using System.Text.Json.Serialization;
using Biostox.Application.Common;
using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Follows;

/// <summary>
/// A follow: <see cref="Kind"/> is <c>structure</c>, <c>subject</c>, <c>company</c>, <c>domain</c>,
/// <c>program</c>, <c>view</c> or <c>development</c> (a watched record: New lists its changes).
/// <see cref="Team"/> says that it is on the team's list rather than the person's own.
/// </summary>
public sealed record FollowView(Guid Id, string Kind, string TargetId, string Label, DateTimeOffset CreatedAt, bool Team)
{
    public static FollowView From(Follow follow) =>
        new(follow.Id, follow.TargetKind, follow.TargetId, follow.Label, follow.CreatedAt, follow.UserId is null);
}

public sealed record FollowRemoved(Guid Id);

/// <summary>A follow with new developments, and how many.</summary>
public sealed record NewGroup(Guid FollowId, string Kind, string Label, int Count);

/// <summary>A New entry: the Explore card plus when it was first seen and the follows it matches.</summary>
public sealed record NewItem(
    string Id,
    DevelopmentKind Kind,
    string Title,
    DateOnly Date,
    string Publisher,
    string Summary,
    IReadOnlyList<string> Domains,
    IReadOnlyList<string> StructureIds,
    int PlaceCount,
    IReadOnlyList<string> Companies,
    bool Enriched,
    DateTimeOffset FirstSeenAt,
    IReadOnlyList<Guid> FollowIds)
{
    public static NewItem From(FeedItem item)
    {
        var c = item.Card;
        return new(c.Id, c.Kind, c.Title, c.Date, c.Publisher, c.Summary, c.Domains, c.StructureIds, c.PlaceCount, c.Companies,
            c.Enriched, item.FirstSeenAt, item.FollowIds);
    }
}

/// <summary>
/// A development whose tracked facts changed in New's window (a study's status, phase, enrollment, dates or results;
/// an award's amount or end date; a preprint's version or journal DOI) and that matches a follow or is watched: the
/// Explore card, its newest change's time, the follows it matches (a watch included), and its changes in the window,
/// newest first (at most 10).
/// </summary>
public sealed record NewChange(
    string Id,
    DevelopmentKind Kind,
    string Title,
    DateOnly Date,
    string Publisher,
    string Summary,
    IReadOnlyList<string> Domains,
    IReadOnlyList<string> StructureIds,
    int PlaceCount,
    IReadOnlyList<string> Companies,
    bool Enriched,
    DateTimeOffset LatestAt,
    IReadOnlyList<Guid> FollowIds,
    IReadOnlyList<DevelopmentChangeView> Changes)
{
    public static NewChange From(FeedChange change)
    {
        var c = change.Card;
        return new(c.Id, c.Kind, c.Title, c.Date, c.Publisher, c.Summary, c.Domains, c.StructureIds, c.PlaceCount, c.Companies,
            c.Enriched, change.LatestAt, change.FollowIds, change.Changes);
    }
}

/// <summary>
/// New: <see cref="SeenUpTo"/> is the caller's marker (null before their first full review); <see cref="Since"/> is where
/// the window starts: the marker, 7 days back without one, at most a year back. <see cref="Groups"/> is computed for
/// the first page only (no cursor); later pages carry null. <see cref="CountsFrom"/> is null when <see cref="Total"/>
/// and the groups count the whole window; when the window holds more developments than one read examines
/// (<see cref="NewFeed.ScanLimit"/>), they count those first seen from that time on, and more may match. A page can
/// hold fewer items than asked for, even none, and still have a <see cref="NextCursor"/>. <see cref="Changes"/>, on
/// the first page and the independent changes pages, lists developments whose tracked facts changed, newest
/// change first (at most <see cref="GetNew.MaxChanges"/>); <see cref="Total"/> and the groups don't count them.
/// </summary>
public sealed record NewResult(DateTimeOffset? SeenUpTo, DateTimeOffset Since, int Total, IReadOnlyList<NewGroup>? Groups,
    IReadOnlyList<NewItem> Items, string? NextCursor, DateTimeOffset? CountsFrom, IReadOnlyList<NewChange>? Changes = null)
{
    public DateTimeOffset? SnapshotAt { get; init; }
    public string? NextChangesCursor { get; init; }
}

/// <summary>
/// The nav badge: matching developments since the marker plus developments with changes since then, counted up to
/// <see cref="GetNewCount.Cap"/>.
/// </summary>
public sealed record NewCount(int Count, DateTimeOffset? SeenUpTo);

public sealed record NewSeen(DateTimeOffset SeenUpTo);

/// <summary>
/// A saved view's Explore state (values: <see cref="Lens"/> as the URL names it, <c>production</c> for
/// the Production lens). <see cref="Subject"/> and <see cref="Place"/> can be carried into any lens.
/// Stored and returned with every default filled in.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SavedViewQuery(string? Lens = null) : ExploreFilters
{
    /// <summary>The filters a <c>view</c> follow matches in New: the view's, without its time window.</summary>
    public ExploreCriteria Criteria() => new(Structure, Q, Domains ?? [], Company, Subject, Place, null, Kinds, Study, With: With);
}

/// <summary>A saved view. <see cref="CanEdit"/>: the caller may rename or delete it.</summary>
public sealed record SavedViewView(
    Guid Id,
    string Name,
    SavedViewQuery Query,
    Person CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool CanEdit);

public sealed record SavedViewRemoved(Guid Id);

/// <summary>
/// Where a page of New continues: an exclusive (time, id) position within an inclusive snapshot. The arrivals and the
/// tracked changes (<see cref="Changes"/>) page on their own.
/// </summary>
public sealed record NewCursor(DateTimeOffset After, DateTimeOffset FirstSeenAt, string Id, int Total, DateTimeOffset? CountsFrom = null)
{
    public DateTimeOffset? SnapshotAt { get; init; }
    public bool Changes { get; init; }

    public string Encode() => CursorText.Encode(Changes ? "changes" : "arrivals",
        After.UtcTicks, FirstSeenAt.UtcTicks, Id, Total, CountsFrom?.UtcTicks, SnapshotAt?.UtcTicks);

    public static NewCursor Parse(string cursor)
    {
        var changes = CursorText.Decode(cursor, "changes");
        var parts = changes.Length > 0 ? changes : CursorText.Decode(cursor, "arrivals");
        return parts is [var after, var seen, var id, var total, var from, var snapshot]
               && CursorText.TryTime(after, out var a) && CursorText.TryTime(seen, out var s)
               && GetDevelopment.IdPattern().IsMatch(id) && CursorText.TryCount(total, out var t)
               && TryOptional(from, out var countsFrom) && TryOptional(snapshot, out var snapshotAt)
            ? new NewCursor(a, s, id, t, countsFrom) { SnapshotAt = snapshotAt, Changes = changes.Length > 0 }
            : throw ExploreFilterException.For("cursor", "The cursor isn't valid; start again from the first page.");
    }

    private static bool TryOptional(string value, out DateTimeOffset? time)
    {
        time = null;
        if (value.Length == 0)
            return true;
        var valid = CursorText.TryTime(value, out var parsed);
        time = parsed;
        return valid;
    }
}
