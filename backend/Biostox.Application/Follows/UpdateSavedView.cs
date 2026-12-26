using Biostox.Application.Common;
using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// Renames a saved view and, when <see cref="Filters"/> is given, replaces its query. Its creator (while a Member
/// or above) or an Admin or Owner; others get 403, and a view outside the workspace is not found (404).
/// </summary>
public sealed record UpdateSavedView(string Sub, string Slug, Guid Id, string Name, string? Lens, ExploreFilters? Filters)
    : IRequest<SavedViewView>;

public sealed class UpdateSavedViewValidator : AbstractValidator<UpdateSavedView>
{
    public UpdateSavedViewValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
        RuleFor(c => c.Name).Must(n => SavedView.CleanName(n ?? "").Length is > 0 and <= SavedView.MaxNameLength)
            .WithMessage($"Name the view (at most {SavedView.MaxNameLength} characters).");
        RuleFor(c => c.Name).Must(n => n is null || UntrustedText.IsClean(n)).WithMessage("A view name can't contain control characters.");
        RuleFor(c => c.Lens).MaximumLength(40);
        RuleFor(c => c.Filters!).SetValidator(new ExploreFiltersValidator()).When(c => c.Filters is not null);
    }
}

public sealed class UpdateSavedViewHandler(WorkspaceAccess access, IFollowStore store, IExploreReader reader, IWorkspaceStore people,
    TimeProvider clock) : IRequestHandler<UpdateSavedView, SavedViewView>
{
    public async Task<SavedViewView> Handle(UpdateSavedView request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var view = await store.ViewAsync(caller.Workspace.Id, request.Id, cancellationToken)
                   ?? throw new RuleException(404, "Saved view not found");
        SavedViewRules.RequireEdit(caller, view);

        var now = clock.GetUtcNow();
        var query = request.Filters is null
            ? view.Query
            : SavedViewRules.Serialize(await SavedViewRules.ResolveAsync(request.Lens, request.Filters, reader,
                DateOnly.FromDateTime(now.UtcDateTime), cancellationToken));
        view.Update(request.Name, query, now);
        await store.UpdateViewAsync(view, cancellationToken);
        return (await SavedViewRules.ToViewsAsync(people, caller, [view], cancellationToken))[0];
    }
}
