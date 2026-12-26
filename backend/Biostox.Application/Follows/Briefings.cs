using Biostox.Application.Common;
using Biostox.Application.Workspaces;
using Biostox.Domain.Workspaces;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>Briefings (Workspaces context). Whether the caller may see the workspace is checked before.</summary>
public interface IBriefingStore
{
    /// <summary>Which briefings the workspace's channel wants. None without a channel that is on.</summary>
    Task<IReadOnlyCollection<string>> EventsAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>The workspace's, tracked. A new one when it had none.</summary>
    Task<Briefing> GetAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <returns>False, and nothing is saved, when somebody else changed the briefing meanwhile.</returns>
    Task<bool> SaveAsync(CancellationToken cancellationToken);
}

/// <param name="NextAt">When the next one is posted, if anything is new then. Null when the workspace's channel wants none.</param>
/// <param name="Comment">What stands at the top of the next one.</param>
public sealed record BriefingView(DateTimeOffset? NextAt, BriefingCommentView? Comment);

/// <param name="By">Who wrote it. Null for somebody who has no name.</param>
public sealed record BriefingCommentView(string Text, string? By);

/// <summary>When the workspace's next briefing goes out, for every member. Where it goes only Owners and Admins see.</summary>
public sealed record GetBriefing(string Sub, string Slug) : IRequest<BriefingView>;

/// <summary>Puts a comment at the top of the next briefing, in place of the one there is. An empty one takes it away.</summary>
public sealed record CommentOnBriefing(string Sub, string Slug, string? Text) : IRequest<BriefingView>;

public sealed class BriefingHandlers(WorkspaceAccess access, IWorkspaceStore people, IBriefingStore briefings, TimeProvider clock)
    : IRequestHandler<GetBriefing, BriefingView>, IRequestHandler<CommentOnBriefing, BriefingView>
{
    public async Task<BriefingView> Handle(GetBriefing request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        return await ViewAsync(await briefings.GetAsync(caller.Workspace.Id, cancellationToken), cancellationToken);
    }

    public async Task<BriefingView> Handle(CommentOnBriefing request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, WorkspacePermission.EditContent, cancellationToken);
        var briefing = await briefings.GetAsync(caller.Workspace.Id, cancellationToken);
        briefing.Say(caller.User.Id, UntrustedText.Clean(request.Text ?? ""));
        var view = await ViewAsync(briefing, cancellationToken);
        if (view is { NextAt: null, Comment: not null })
            throw new RuleException(409, "This workspace posts no briefings, so there is none to comment on.");
        if (!await briefings.SaveAsync(cancellationToken))
            throw new RuleException(409, "A briefing or another comment came in just now. Reload the page and try again.");
        return view;
    }

    private async Task<BriefingView> ViewAsync(Briefing briefing, CancellationToken cancellationToken)
    {
        var next = BriefingSchedule.Next(clock.GetUtcNow(), await briefings.EventsAsync(briefing.WorkspaceId, cancellationToken));
        return new BriefingView(next, briefing is not { Comment: { } text, CommentBy: { } by } ? null
            : new BriefingCommentView(text, (await people.NamesAsync([by], cancellationToken)).GetValueOrDefault(by)));
    }
}
