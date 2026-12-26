using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// Unfollows, for the caller or for the team, whichever list it is on. Another person's follow, or one in another
/// workspace, is not found (404). With <see cref="OwnOnly"/> the team's list stays as it is.
/// </summary>
public sealed record RemoveFollow(string Sub, string Slug, Guid Id, bool OwnOnly = false) : IRequest<FollowRemoved>;

public sealed class RemoveFollowValidator : AbstractValidator<RemoveFollow>
{
    public RemoveFollowValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class RemoveFollowHandler(WorkspaceAccess access, IFollowStore store) : IRequestHandler<RemoveFollow, FollowRemoved>
{
    public async Task<FollowRemoved> Handle(RemoveFollow request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var follow = (await store.FollowsAsync(caller.Workspace.Id, caller.User.Id, cancellationToken)).FirstOrDefault(f => f.Id == request.Id)
                     ?? throw new RuleException(404, "Follow not found");
        if (follow.UserId is null)
        {
            if (request.OwnOnly)
                throw new RuleException(409, "This is on the team's list, which is changed in Biostox, under New.");
            await access.RequireListAsync(request.Sub, request.Slug, team: true, cancellationToken);
        }
        await store.RemoveFollowAsync(caller.Workspace.Id, follow.UserId, follow.Id, cancellationToken);
        return new FollowRemoved(request.Id);
    }
}
