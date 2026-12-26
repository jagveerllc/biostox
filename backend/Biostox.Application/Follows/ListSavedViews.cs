using Biostox.Application.Workspaces;
using Biostox.Application.Explore;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>The workspace's saved views, by name, for any member; <c>canEdit</c> says which the caller may change.</summary>
public sealed record ListSavedViews(string Sub, string Slug) : IRequest<IReadOnlyList<SavedViewView>>;

public sealed class ListSavedViewsValidator : AbstractValidator<ListSavedViews>
{
    public ListSavedViewsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class ListSavedViewsHandler(WorkspaceAccess access, IFollowStore store, IWorkspaceStore people)
    : IRequestHandler<ListSavedViews, IReadOnlyList<SavedViewView>>
{
    public async Task<IReadOnlyList<SavedViewView>> Handle(ListSavedViews request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var views = await store.ViewsAsync(caller.Workspace.Id, cancellationToken);
        return await SavedViewRules.ToViewsAsync(people, caller, views, cancellationToken);
    }
}
