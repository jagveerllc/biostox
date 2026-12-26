using Biostox.Application.Workspaces;
using Biostox.Application.Explore;
using Biostox.Domain.Follows;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// New: developments first seen after the caller's marker (the last 7 days before their first full review, and never more
/// than a year back) that match any of their follows here, newest first, with how many match each follow on the
/// first page. Each request examines at most <see cref="NewFeed.ScanLimit"/> developments, so a long window costs no
/// more than a short one: its counts then cover the newest part of it (<see cref="NewResult.CountsFrom"/>), and a
/// page may come back short with a next cursor. A <c>view</c> follow matches the view's filters without its time window. Reading doesn't move the
/// marker; <see cref="MarkNewSeen"/> does. The first page also lists what changed in the window on records that match
/// a follow or are watched (<c>development</c> follows), whenever they were first seen.
/// </summary>
public sealed record GetNew(string Sub, string Slug, string? Cursor = null, int Limit = GetNew.DefaultLimit) : IRequest<NewResult>
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;

    /// <summary>The first page lists at most this many changed developments.</summary>
    public const int MaxChanges = 50;
}

public sealed class GetNewValidator : AbstractValidator<GetNew>
{
    public GetNewValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Cursor).MaximumLength(400);
        RuleFor(q => q.Limit).InclusiveBetween(1, GetNew.MaxLimit);
    }
}

public sealed class GetNewHandler(WorkspaceAccess access, IFollowStore store, IFeedReader feed, TimeProvider clock)
    : IRequestHandler<GetNew, NewResult>
{
    public async Task<NewResult> Handle(GetNew request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var cursor = request.Cursor is null ? null : NewCursor.Parse(request.Cursor);
        var (workspaceId, userId) = (caller.Workspace.Id, caller.User.Id);
        var seenUpTo = await store.SeenUpToAsync(workspaceId, userId, cancellationToken);
        var follows = await store.FollowsAsync(workspaceId, userId, cancellationToken);
        var now = clock.GetUtcNow();
        // A cursor keeps its page's window, but can't reach further back than New ever does.
        var after = cursor is null ? NewFeed.WindowStart(seenUpTo, now) : Max(cursor.After, now - NewFeed.MaxWindow);
        var criteria = await NewFeed.CriteriaAsync(store, workspaceId, follows, after, cancellationToken);
        if (criteria.Follows.Count == 0)
            return new NewResult(seenUpTo, after, 0, cursor is null ? [] : null, [], null, null, cursor is null ? [] : null);

        // A single committed watermark fences both streams before the first read, even on a tied batch.
        var snapshot = cursor?.SnapshotAt ?? await store.WatermarkAsync(cancellationToken);
        if (snapshot is null)
            return new NewResult(seenUpTo, after, 0, [], [], null, null, []);
        criteria = criteria with { UpTo = snapshot, Reviewer = new FeedReviewer(workspaceId, userId) };
        var position = cursor is null ? null : new FeedPosition(cursor.FirstSeenAt, cursor.Id);
        var changesPage = cursor is null or { Changes: true }
            ? await feed.ChangePageAsync(criteria with { ChangeAfter = position }, GetNew.MaxChanges, cancellationToken)
            : null;
        var changes = changesPage?.Changes.Select(NewChange.From).ToList();
        var nextChanges = changesPage?.Next is { } ch
            ? new NewCursor(after, ch.FirstSeenAt, ch.Id, 0) { SnapshotAt = snapshot, Changes = true }.Encode() : null;
        if (cursor is { Changes: true })
            return new NewResult(seenUpTo, after, 0, null, [], null, null, changes)
                { SnapshotAt = snapshot, NextChangesCursor = nextChanges };

        var page = await feed.PageAsync(criteria, position, request.Limit, cancellationToken);
        IReadOnlyList<NewGroup>? groups = null;
        int total;
        DateTimeOffset? countsFrom;
        if (cursor is null)
        {
            var counts = await feed.CountsAsync(criteria, cancellationToken);
            total = counts.Total;
            countsFrom = counts.CountedFrom;
            groups = follows.Where(f => counts.ByFollow.ContainsKey(f.Id))
                .Select(f => new NewGroup(f.Id, f.TargetKind, f.Label, counts.ByFollow[f.Id]))
                .OrderByDescending(g => g.Count).ThenBy(g => g.Label, StringComparer.OrdinalIgnoreCase).ToList();
        }
        else
        {
            total = cursor.Total;
            countsFrom = cursor.CountsFrom;
        }
        var next = page.Next is { } n ? new NewCursor(after, n.FirstSeenAt, n.Id, total, countsFrom) { SnapshotAt = snapshot }.Encode() : null;
        return new NewResult(seenUpTo, after, total, groups, page.Items.Select(NewItem.From).ToList(), next, countsFrom, changes)
            { SnapshotAt = snapshot, NextChangesCursor = nextChanges };
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}

/// <summary>New's window and the follows it matches, shared by the page and the badge.</summary>
public static class NewFeed
{
    /// <summary>Until the first full review, New looks this far back.</summary>
    public static readonly TimeSpan FirstVisitWindow = TimeSpan.FromDays(7);

    /// <summary>However old the marker, New shows at most this far back (Explore covers anything older).</summary>
    public static readonly TimeSpan MaxWindow = TimeSpan.FromDays(365);

    /// <summary>
    /// The most developments one read of New examines, newest first: a page, the counts and the badge stay as quick
    /// for a year-old marker as for a day-old one. Counts over a window with more developments than this cover its
    /// newest part, and paging goes on past it.
    /// </summary>
    public const int ScanLimit = 20_000;

    /// <summary>Where New's window starts: after the marker (7 days back before the first full review), at most a year back.</summary>
    public static DateTimeOffset WindowStart(DateTimeOffset? seenUpTo, DateTimeOffset now)
    {
        var start = seenUpTo ?? now - FirstVisitWindow;
        return start < now - MaxWindow ? now - MaxWindow : start;
    }

    /// <summary>
    /// The follows as New matches them. A <c>view</c> follow carries its view's filters; one whose view is gone is
    /// left out, and so is the team's of something the person follows themselves.
    /// </summary>
    public static async Task<FeedCriteria> CriteriaAsync(IFollowStore store, Guid workspaceId, IReadOnlyList<Follow> follows,
        DateTimeOffset after, CancellationToken cancellationToken)
    {
        var views = follows.Any(f => f.TargetKind == FollowKind.View)
            ? (await store.ViewsAsync(workspaceId, cancellationToken)).ToDictionary(v => v.Id.ToString())
            : [];
        var matched = new List<FeedFollow>(follows.Count);
        foreach (var follow in follows.OrderBy(f => f.UserId is null).DistinctBy(f => (f.TargetKind, f.TargetId)))
        {
            if (follow.TargetKind != FollowKind.View)
                matched.Add(new FeedFollow(follow.Id, follow.TargetKind, follow.TargetId));
            else if (views.TryGetValue(follow.TargetId, out var view))
                matched.Add(new FeedFollow(follow.Id, follow.TargetKind, follow.TargetId, SavedViewRules.Parse(view.Query).Criteria()));
        }
        return new FeedCriteria(after, matched);
    }
}
