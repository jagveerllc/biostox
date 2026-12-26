using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// Deletes a saved view and everyone's follows of it. Its creator (while a Member or above) or an Admin or Owner;
/// others get 403, and a view outside the workspace is not found (404).
/// </summary>
public sealed record DeleteSavedView(string Sub, string Slug, Guid Id) : IRequest<SavedViewRemoved>;

public sealed class DeleteSavedViewValidator : AbstractValidator<DeleteSavedView>
{
    public DeleteSavedViewValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class DeleteSavedViewHandler(WorkspaceAccess access, IFollowStore store) : IRequestHandler<DeleteSavedView, SavedViewRemoved>
{
    public async Task<SavedViewRemoved> Handle(DeleteSavedView request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var view = await store.ViewAsync(caller.Workspace.Id, request.Id, cancellationToken)
                   ?? throw new RuleException(404, "Saved view not found");
        SavedViewRules.RequireEdit(caller, view);
        await store.DeleteViewAsync(view, cancellationToken);
        return new SavedViewRemoved(view.Id);
    }
}
