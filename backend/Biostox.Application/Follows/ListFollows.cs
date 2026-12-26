using Biostox.Application.Workspaces;
using Biostox.Application.Explore;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>The caller's own follows in the workspace and the team's, newest first. Another member's own never appear.</summary>
public sealed record ListFollows(string Sub, string Slug) : IRequest<IReadOnlyList<FollowView>>;

public sealed class ListFollowsValidator : AbstractValidator<ListFollows>
{
    public ListFollowsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class ListFollowsHandler(WorkspaceAccess access, IFollowStore store) : IRequestHandler<ListFollows, IReadOnlyList<FollowView>>
{
    public async Task<IReadOnlyList<FollowView>> Handle(ListFollows request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var follows = await store.FollowsAsync(caller.Workspace.Id, caller.User.Id, cancellationToken);
        return follows.Select(FollowView.From).ToList();
    }
}
