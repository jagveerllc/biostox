using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Follows;
using Biostox.Domain.Follows;
using static Jagveer.Platform.Runtime.Tools.ToolSchema;

namespace Biostox.Application.Tools;

/// <summary>The follow shapes the follow tools share.</summary>
public static class FollowShapes
{
    public static JsonObject Follow() => Obj(
        Req("id", Id("The follow's id, for unfollow")),
        Req("kind", OneOf(FollowKind.All)),
        Req("targetId", Str()),
        Req("label", Str()),
        Req("createdAt", Timestamp()),
        Req("team", Bool("On the list the team shares, not the person's own")));

    public static FollowView Clip(FollowView follow, TextClipper clip) => follow with { Label = clip.Clip(follow.Label) };

    public static string Line(FollowView follow) =>
        $"- **{ToolText.Inline(follow.Label, 200)}** ({follow.Kind} `{follow.TargetId}`){(follow.Team ? " · on the team's list" : "")} · follow id `{follow.Id}`\n";
}

/// <summary>
/// <c>whats_new</c>: New for the person, unreviewed developments that match their
/// follows, and on the first page what changed on followed or watched ones. Reading it never moves their marker.
/// </summary>
public sealed class WhatsNewTool(ToolServices services) : BiostoxTool<WhatsNewTool.Input>(services)
{
    public sealed record Input(string? Cursor, int? Limit);

    public const int MaxLimit = 25;
    public const int DefaultLimit = 10;

    /// <summary>The first page lists at most this many changed developments, each with at most <see cref="MaxChangesEach"/> changes.</summary>
    public const int MaxChanged = 10;
    public const int MaxChangesEach = 5;

    private static readonly JsonElement InputJson = Root(Obj(
        Opt("cursor", Str("nextCursor from the previous page", maxLength: 400)),
        Opt("limit", Int(1, MaxLimit, $"At most this many developments (default {DefaultLimit})"))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("seenUpTo", OrNull(Timestamp("Last full review marker; null until the first full review"))),
        Req("since", Timestamp("Where the window starts: the marker, at most a year back")),
        Req("total", Count()),
        Req("countsFrom", OrNull(Timestamp(
            "Null when total and groups count the whole window; otherwise they count what arrived from this time on, and more may match before it"))),
        Req("groups", OrNull(List(Obj(Req("followId", Id()), Req("kind", OneOf(FollowKind.All)), Req("label", Str()), Req("count", Count())),
            maxItems: 50, description: "How many arrived for each follow, on the first page"))),
        Req("items", List(ToolShapes.CardProperties(
            Req("firstSeenAt", Timestamp("When Biostox first saw it")),
            Req("followIds", List(Id(), description: "The follows it matches"))), maxItems: MaxLimit)),
        Req("changed", OrNull(List(ToolShapes.CardProperties(
                Req("latestAt", Timestamp("When Biostox saw its newest change")),
                Req("followIds", List(Id(), description: "The follows it matches, a watch included")),
                Req("changes", List(ToolShapes.Change(), maxItems: MaxChangesEach, description: "Newest first"))),
            maxItems: MaxChanged,
            description: "On the first page: followed or watched developments whose status, phases, enrollment, dates or results changed in the window, newest change first"))),
        Req("nextCursor", OrNull(Str())),
        Req("truncated", Bool())));

    public override string Name => "whats_new";
    public override string Title => "Check updates on your follows";
    protected override string About =>
        "Lists what's new for the person in this workspace: unreviewed developments since their last full review " +
        "(at most a year back) that match their follows, newest first, with counts per follow; the first page also lists followed " +
        "or watched developments whose tracked facts changed (a study's status, phases, enrollment, completion dates, results). " +
        "A page can come back short, or empty, with a nextCursor when older matches remain. Doesn't mark anything as seen.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var result = await Services.Mediator.Send(new GetNew(caller.Sub, caller.WorkspaceSlug, input.Cursor, input.Limit ?? DefaultLimit), cancellationToken);
        var clip = new TextClipper();
        var groups = result.Groups?.Take(50).Select(g => g with { Label = clip.Clip(g.Label) }).ToList();
        var items = result.Items.Select(i => new Item(
            ToolCard.From(new ExploreCard(i.Id, i.Kind, i.Title, i.Date, i.Publisher, i.Summary, i.Domains, i.StructureIds, i.PlaceCount, i.Companies, i.Enriched),
                ToolText.DevelopmentLink(Services.App, caller.WorkspaceSlug, i.Id), clip), i.FirstSeenAt, i.FollowIds)).ToList();
        var labels = (result.Groups ?? []).ToDictionary(g => g.FollowId, g => g.Label);
        var changed = result.Changes?.Take(MaxChanged).Select(c => new Changed(
            ToolCard.From(new ExploreCard(c.Id, c.Kind, c.Title, c.Date, c.Publisher, c.Summary, c.Domains, c.StructureIds, c.PlaceCount, c.Companies, c.Enriched),
                ToolText.DevelopmentLink(Services.App, caller.WorkspaceSlug, c.Id), clip),
            c.LatestAt, c.FollowIds, c.Changes.Take(MaxChangesEach).Select(x => ToolShapes.Clip(x, clip)).ToList())).ToList();
        var changesCut = result.NextChangesCursor is not null || result.Changes is { } all && (all.Count > MaxChanged || all.Take(MaxChanged).Any(c => c.Changes.Count > MaxChangesEach));
        return FitList(items, items.Count, (shown, cut) =>
        {
            var next = cut ? null : result.NextCursor;
            var truncated = cut || clip.Cut || changesCut || (result.Groups?.Count ?? 0) > 50;
            var text = new StringBuilder();
            if (result.CountsFrom is { } from)
                text.Append(CultureInfo.InvariantCulture,
                    $"At least {result.Total} new since {ToolShapes.Time(result.Since)} (counted for what arrived from {ToolShapes.Time(from)} on); {shown.Count} shown.\n");
            else
                text.Append(CultureInfo.InvariantCulture, $"{result.Total} new since {ToolShapes.Time(result.Since)}; {shown.Count} shown.\n");
            if (groups is { Count: > 0 })
                text.Append("By follow: ").Append(string.Join("; ", groups.Select(g => $"{ToolText.Inline(g.Label, 120)} ({g.Kind}) {g.Count}"))).Append('\n');
            text.Append('\n');
            for (var i = 0; i < shown.Count; i++)
            {
                var matched = string.Join(", ", shown[i].FollowIds.Select(id => labels.TryGetValue(id, out var l) ? ToolText.Inline(l, 80) : id.ToString()));
                ToolShapes.AppendCard(text, i + 1, shown[i].Card, $"first seen {ToolShapes.Time(shown[i].FirstSeenAt)}{(matched.Length > 0 ? $" · for {matched}" : "")}");
            }
            if (changed is { Count: > 0 })
            {
                text.Append("\nChanged:\n");
                for (var i = 0; i < changed.Count; i++)
                {
                    ToolShapes.AppendCard(text, i + 1, changed[i].Card, $"changed {ToolShapes.Time(changed[i].LatestAt)}");
                    foreach (var change in changed[i].Changes)
                        text.Append("   ").Append(ToolShapes.ChangeLine(change));
                }
            }
            if (result.NextChangesCursor is not null)
                text.AppendLine("More changes may match. Continue reviewing in New.");
            ToolShapes.AppendNext(text, next, truncated);
            var structured = new
            {
                result.SeenUpTo, result.Since, result.Total, result.CountsFrom, Groups = groups,
                Items = shown.Select(s => new
                {
                    s.Card.Id, s.Card.Kind, s.Card.Title, s.Card.Date, s.Card.Publisher, s.Card.Summary, s.Card.Domains, s.Card.StructureIds,
                    s.Card.PlaceCount, s.Card.Companies, s.Card.Enriched, s.Card.Url, s.FirstSeenAt, s.FollowIds
                }).ToList(),
                Changed = changed?.Select(s => new
                {
                    s.Card.Id, s.Card.Kind, s.Card.Title, s.Card.Date, s.Card.Publisher, s.Card.Summary, s.Card.Domains, s.Card.StructureIds,
                    s.Card.PlaceCount, s.Card.Companies, s.Card.Enriched, s.Card.Url, s.LatestAt, s.FollowIds, s.Changes
                }).ToList(),
                NextCursor = next, Truncated = truncated
            };
            return new ToolOutput(structured, text.ToString(), truncated, next);
        });
    }

    private sealed record Item(ToolCard Card, DateTimeOffset FirstSeenAt, IReadOnlyList<Guid> FollowIds);

    private sealed record Changed(ToolCard Card, DateTimeOffset LatestAt, IReadOnlyList<Guid> FollowIds, IReadOnlyList<DevelopmentChangeView> Changes);
}

/// <summary><c>list_follows</c>: the person's follows in this workspace and their team's, newest first, 50 a page.</summary>
public sealed class ListFollowsTool(ToolServices services) : BiostoxTool<ListFollowsTool.Input>(services)
{
    public sealed record Input(string? Cursor);

    public const int PageSize = 50;

    private static readonly JsonElement InputJson = Root(Obj(Opt("cursor", Str("nextCursor from the previous page", maxLength: 100))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("total", Count()),
        Req("follows", List(FollowShapes.Follow(), maxItems: PageSize)),
        Req("nextCursor", OrNull(Str())),
        Req("truncated", Bool())));

    public override string Name => "list_follows";
    public override string Title => "List your follows";
    protected override string About =>
        "Lists what the person follows in this workspace (structures, subjects, companies, domains, programs, saved views and watched developments), and what is on the list their team shares, newest first, 50 a page.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var offset = OffsetCursor.Parse(input.Cursor);
        var all = await Services.Mediator.Send(new ListFollows(caller.Sub, caller.WorkspaceSlug), cancellationToken);
        var clip = new TextClipper();
        var page = all.Skip(offset).Take(PageSize).Select(f => FollowShapes.Clip(f, clip)).ToList();
        var next = offset + page.Count < all.Count ? OffsetCursor.Encode(offset + page.Count) : null;
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{all.Count} follows; {page.Count} shown.\n\n");
        foreach (var follow in page)
            text.Append(FollowShapes.Line(follow));
        ToolShapes.AppendNext(text, next, clip.Cut);
        return new ToolOutput(new { Total = all.Count, Follows = page, NextCursor = next, Truncated = clip.Cut }, text.ToString(), clip.Cut, next);
    }
}

/// <summary><c>follow</c>: follows a structure, subject, company, domain, program or saved view, or watches a development, for the person.</summary>
public sealed class FollowTool(ToolServices services) : BiostoxTool<FollowTool.Input>(services)
{
    public sealed record Input(string Kind, string TargetId);

    private static readonly JsonElement InputJson = Root(Obj(
        Req("kind", OneOf(FollowKind.All, "What to follow")),
        Req("targetId", Str("A structure or domain id from list_structures, a subject id from search_subjects, a market symbol " +
                            "from list_companies, a program id from a Biostox /programs/{id} link, " +
                            "a saved view's id from list_saved_views, or a development id from search_developments",
            maxLength: Domain.Follows.Follow.MaxTargetIdLength, minLength: 1))));

    private static readonly JsonElement OutputJson = Root(Obj(Req("follow", FollowShapes.Follow())));

    public override string Name => "follow";
    public override string Title => "Follow in Biostox";
    protected override string About =>
        "Follows something for the person in this workspace, so new developments about it show in their New list; following a " +
        "development (kind development) watches it, so changes to its status, phases, enrollment, dates or results show there. " +
        "Following it again returns the same follow. A person follows at most 1,000 things in a workspace.";
    public override ToolScope Scope => ToolScope.Follow;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var follow = await Services.Mediator.Send(new AddFollow(caller.Sub, caller.WorkspaceSlug, input.Kind, input.TargetId), cancellationToken);
        var clip = new TextClipper();
        var shown = FollowShapes.Clip(follow, clip);
        return new ToolOutput(new { Follow = shown }, $"Following:\n{FollowShapes.Line(shown)}", clip.Cut);
    }
}

/// <summary><c>unfollow</c>: removes one of the person's follows.</summary>
public sealed class UnfollowTool(ToolServices services) : BiostoxTool<UnfollowTool.Input>(services)
{
    public sealed record Input(Guid Id);

    private static readonly JsonElement InputJson = Root(Obj(Req("id", Id("The follow's id, from list_follows or follow"))));

    private static readonly JsonElement OutputJson = Root(Obj(Req("id", Id("The follow removed"))));

    public override string Name => "unfollow";
    public override string Title => "Remove a follow";
    protected override string About => "Removes one of the person's own follows in this workspace, by its id. The team's list can't be changed here.";
    public override ToolScope Scope => ToolScope.Follow;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var removed = await Services.Mediator.Send(new RemoveFollow(caller.Sub, caller.WorkspaceSlug, input.Id, OwnOnly: true), cancellationToken);
        return new ToolOutput(new { removed.Id }, $"Unfollowed `{removed.Id}`.");
    }
}

/// <summary><c>list_saved_views</c>: the workspace's saved Explore views, by name, 50 a page.</summary>
public sealed class ListSavedViewsTool(ToolServices services) : BiostoxTool<ListSavedViewsTool.Input>(services)
{
    public sealed record Input(string? Cursor);

    public const int PageSize = 50;

    private static readonly JsonElement InputJson = Root(Obj(Opt("cursor", Str("nextCursor from the previous page", maxLength: 100))));

    private static readonly JsonElement OutputJson = Root(Obj(
        Req("total", Count()),
        Req("views", List(Obj(
            Req("id", Id("The view's id, to follow it")),
            Req("name", Str()),
            Req("query", Obj("Explore's state; lens is as the address names it, and the rest are search_developments filters",
                Req("lens", Str()), Req("structure", OrNull(Str())), Req("q", OrNull(Str())), Req("domains", List(Str())),
                Req("company", OrNull(Str())), Req("subject", OrNull(Str())), Req("with", OrNull(Str())), Req("place", OrNull(Str())), Req("since", Str()),
                Req("kinds", List(Str())), Req("study", List(Str())))),
            Req("createdBy", Obj(Req("id", Id()), Req("name", Str()))),
            Req("createdAt", Timestamp()),
            Req("updatedAt", Timestamp())), maxItems: PageSize)),
        Req("nextCursor", OrNull(Str())),
        Req("truncated", Bool())));

    public override string Name => "list_saved_views";
    public override string Title => "List saved views";
    protected override string About =>
        "Lists the workspace's saved Explore views by name, 50 a page; each holds Explore filters that search_developments takes.";
    public override ToolScope Scope => ToolScope.Read;
    public override JsonElement InputSchema => InputJson;
    public override JsonElement OutputSchema => OutputJson;

    protected override async Task<ToolOutput> ExecuteAsync(ToolCaller caller, Input input, CancellationToken cancellationToken)
    {
        var offset = OffsetCursor.Parse(input.Cursor);
        var all = await Services.Mediator.Send(new ListSavedViews(caller.Sub, caller.WorkspaceSlug), cancellationToken);
        var clip = new TextClipper();
        var page = all.Skip(offset).Take(PageSize).Select(v => new
        {
            v.Id, Name = clip.Clip(v.Name), Query = v.Query with { Q = clip.ClipOrNull(v.Query.Q) },
            CreatedBy = new { v.CreatedBy.Id, Name = clip.Clip(v.CreatedBy.Name) }, v.CreatedAt, v.UpdatedAt
        }).ToList();
        var next = offset + page.Count < all.Count ? OffsetCursor.Encode(offset + page.Count) : null;
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{all.Count} saved views; {page.Count} shown.\n\n");
        foreach (var view in page)
        {
            var q = view.Query;
            static string? List(string name, IReadOnlyList<string>? values) => values is { Count: > 0 } ? $"{name} {string.Join(",", values)}" : null;
            var filters = new[]
            {
                q.Structure is null ? null : $"structure {q.Structure}", q.Q is null ? null : $"q \"{ToolText.Inline(q.Q, 120)}\"",
                List("domains", q.Domains), q.Company is null ? null : $"company {q.Company}",
                q.Subject is null ? null : $"subject {q.Subject}", q.With is null ? null : $"with {q.With}", q.Place is null ? null : $"place {q.Place}", $"since {q.Since}",
                List("kinds", q.Kinds), List("study", q.Study)
            }.Where(f => f is not null);
            text.Append(CultureInfo.InvariantCulture, $"- **{ToolText.Inline(view.Name, 120)}** · lens {q.Lens} · {string.Join(" · ", filters)} · by {ToolText.Inline(view.CreatedBy.Name, 80)} · id `{view.Id}`\n");
        }
        ToolShapes.AppendNext(text, next, clip.Cut);
        return new ToolOutput(new { Total = all.Count, Views = page, NextCursor = next, Truncated = clip.Cut }, text.ToString(), clip.Cut, next);
    }
}
