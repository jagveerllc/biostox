using Biostox.Application.Workspaces;
using Biostox.Application.Explore;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// The nav badge: how many developments New would show, new ones and changed ones (a development both new and changed
/// counts twice), counted no further than <see cref="Cap"/>.
/// </summary>
public sealed record GetNewCount(string Sub, string Slug) : IRequest<NewCount>
{
    public const int Cap = 100;
}

public sealed class GetNewCountValidator : AbstractValidator<GetNewCount>
{
    public GetNewCountValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class GetNewCountHandler(WorkspaceAccess access, IFollowStore store, IFeedReader feed, TimeProvider clock)
    : IRequestHandler<GetNewCount, NewCount>
{
    public async Task<NewCount> Handle(GetNewCount request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var (workspaceId, userId) = (caller.Workspace.Id, caller.User.Id);
        var seenUpTo = await store.SeenUpToAsync(workspaceId, userId, cancellationToken);
        var follows = await store.FollowsAsync(workspaceId, userId, cancellationToken);
        if (follows.Count == 0)
            return new NewCount(0, seenUpTo);
        var criteria = await NewFeed.CriteriaAsync(store, workspaceId, follows, NewFeed.WindowStart(seenUpTo, clock.GetUtcNow()),
            cancellationToken);
        if (criteria.Follows.Count == 0)
            return new NewCount(0, seenUpTo);
        criteria = criteria with { Reviewer = new FeedReviewer(workspaceId, userId) };
        var count = await feed.CountAsync(criteria, GetNewCount.Cap, cancellationToken);
        if (count < GetNewCount.Cap)
            count += await feed.ChangedCountAsync(criteria, GetNewCount.Cap - count, cancellationToken);
        return new NewCount(count, seenUpTo);
    }
}
