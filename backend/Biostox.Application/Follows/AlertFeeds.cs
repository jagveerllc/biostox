using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Follows;
using Biostox.Domain.Workspaces;
using FluentValidation;
using Jagveer.Platform.Runtime.SignIn;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// A feed as its owner sees it: what it lists (<c>new</c>, <c>calendar</c>, or a saved view by <see cref="ViewId"/> and name), the
/// secret's first characters, and when it was made and last read. The URL itself is shown once, when it is made.
/// </summary>
public sealed record AlertFeedView(Guid Id, string Kind, Guid? ViewId, string Name, string Prefix, DateTimeOffset CreatedAt,
    DateTimeOffset? LastReadAt)
{
    public const string NewName = "New";
    public const string CalendarName = "Calendar";

    public static AlertFeedView From(AlertFeed feed, string? viewName) =>
        new(feed.Id, feed.Kind, feed.ViewId, feed.Kind switch
        {
            AlertFeedKind.New => NewName,
            AlertFeedKind.Calendar => CalendarName,
            _ => viewName ?? "Saved view"
        }, feed.Prefix, feed.CreatedAt, feed.LastReadAt);
}

/// <summary>A new feed: its secret and the path to read it at (once), and the feed.</summary>
public sealed record CreatedAlertFeed(string Secret, string Path, AlertFeedView Feed);

public sealed record AlertFeedRevoked(Guid Id);

/// <summary>
/// Makes a private feed for the caller in the workspace: of their New (<c>new</c>), of one saved view (<c>view</c>,
/// <see cref="ViewId"/>) or of their calendar (<c>calendar</c>). Personal, so any member may. At most <see cref="AlertFeed.MaxPerPerson"/> per
/// person and workspace (409 <c>feed-limit</c>); a view that isn't in the workspace is 400 <c>feed-target</c>.
/// </summary>
public sealed record CreateAlertFeed(string Sub, string Slug, string Kind, Guid? ViewId) : IRequest<CreatedAlertFeed>;

public sealed class CreateAlertFeedValidator : AbstractValidator<CreateAlertFeed>
{
    public CreateAlertFeedValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
        RuleFor(c => c.Kind).Must(AlertFeedKind.IsKnown).WithMessage("A feed lists new, view or calendar.");
        RuleFor(c => c.ViewId).NotNull().NotEqual(Guid.Empty).When(c => c.Kind == AlertFeedKind.View)
            .WithMessage("Name the saved view the feed lists.");
        RuleFor(c => c.ViewId).Null().When(c => c.Kind != AlertFeedKind.View).WithMessage("Only the feed of a saved view names one.");
    }
}

public sealed class CreateAlertFeedHandler(WorkspaceAccess access, IAlertStore alerts, IFollowStore follows, TimeProvider clock)
    : IRequestHandler<CreateAlertFeed, CreatedAlertFeed>
{
    public async Task<CreatedAlertFeed> Handle(CreateAlertFeed request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        string? viewName = null;
        if (request.ViewId is { } viewId)
            viewName = (await follows.ViewAsync(caller.Workspace.Id, viewId, cancellationToken))?.Name ?? throw new FeedTargetException();
        var secret = SecretTokens.Create(AlertFeed.SecretPrefix);
        var feed = AlertFeed.Create(caller.Workspace.Id, caller.User.Id, request.Kind, request.ViewId, secret[..AlertFeed.PrefixLength],
            SecretTokens.Hash(secret), clock.GetUtcNow());
        await alerts.AddFeedAsync(feed, cancellationToken);
        // Some calendar apps go by the ending of an address.
        var path = $"/api/feeds/{secret}{(feed.Kind == AlertFeedKind.Calendar ? ReadAlertFeed.CalendarSuffix : "")}";
        return new CreatedAlertFeed(secret, path, AlertFeedView.From(feed, viewName));
    }
}

/// <summary>The caller's feeds in the workspace, newest first.</summary>
public sealed record ListAlertFeeds(string Sub, string Slug) : IRequest<IReadOnlyList<AlertFeedView>>;

public sealed class ListAlertFeedsValidator : AbstractValidator<ListAlertFeeds>
{
    public ListAlertFeedsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class ListAlertFeedsHandler(WorkspaceAccess access, IAlertStore alerts, IFollowStore follows)
    : IRequestHandler<ListAlertFeeds, IReadOnlyList<AlertFeedView>>
{
    public async Task<IReadOnlyList<AlertFeedView>> Handle(ListAlertFeeds request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var feeds = await alerts.FeedsAsync(caller.Workspace.Id, caller.User.Id, cancellationToken);
        var views = feeds.Any(f => f.ViewId is not null)
            ? (await follows.ViewsAsync(caller.Workspace.Id, cancellationToken)).ToDictionary(v => v.Id, v => v.Name)
            : [];
        return feeds.Select(f => AlertFeedView.From(f, f.ViewId is { } id ? views.GetValueOrDefault(id) : null)).ToList();
    }
}

/// <summary>Revokes (deletes) one of the caller's feeds; its URL stops working at once. Not theirs: 404.</summary>
public sealed record RevokeAlertFeed(string Sub, string Slug, Guid Id) : IRequest<AlertFeedRevoked>;

public sealed class RevokeAlertFeedValidator : AbstractValidator<RevokeAlertFeed>
{
    public RevokeAlertFeedValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class RevokeAlertFeedHandler(WorkspaceAccess access, IAlertStore alerts) : IRequestHandler<RevokeAlertFeed, AlertFeedRevoked>
{
    public async Task<AlertFeedRevoked> Handle(RevokeAlertFeed request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        return await alerts.RemoveFeedAsync(caller.Workspace.Id, caller.User.Id, request.Id, cancellationToken)
            ? new AlertFeedRevoked(request.Id)
            : throw new RuleException(404, "Feed not found.");
    }
}
