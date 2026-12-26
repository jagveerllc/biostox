using Biostox.Application.Workspaces;
using Biostox.Application.Common;
using Biostox.Application.Explore;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// Saves an Explore view (its lens and filters) to the workspace under a name. Members and above; the name is
/// unique in the workspace ignoring case (409 <c>view-name-taken</c>), at most 500 views (409 <c>view-limit</c>).
/// </summary>
public sealed record CreateSavedView(string Sub, string Slug, string Name, string? Lens, ExploreFilters Filters) : IRequest<SavedViewView>;

public sealed class CreateSavedViewValidator : AbstractValidator<CreateSavedView>
{
    public CreateSavedViewValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
        RuleFor(c => c.Name).Must(n => SavedView.CleanName(n ?? "").Length is > 0 and <= SavedView.MaxNameLength)
            .WithMessage($"Name the view (at most {SavedView.MaxNameLength} characters).");
        RuleFor(c => c.Name).Must(n => n is null || UntrustedText.IsClean(n)).WithMessage("A view name can't contain control characters.");
        RuleFor(c => c.Lens).MaximumLength(40);
        RuleFor(c => c.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
    }
}

public sealed class CreateSavedViewHandler(WorkspaceAccess access, IFollowStore store, IExploreReader reader, IWorkspaceStore people,
    TimeProvider clock) : IRequestHandler<CreateSavedView, SavedViewView>
{
    public async Task<SavedViewView> Handle(CreateSavedView request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, WorkspacePermission.EditContent, cancellationToken);
        var now = clock.GetUtcNow();
        var query = await SavedViewRules.ResolveAsync(request.Lens, request.Filters, reader, DateOnly.FromDateTime(now.UtcDateTime),
            cancellationToken);
        var view = SavedView.Create(caller.Workspace.Id, caller.User.Id, request.Name, SavedViewRules.Serialize(query), now);
        await store.AddViewAsync(view, cancellationToken);
        return (await SavedViewRules.ToViewsAsync(people, caller, [view], cancellationToken))[0];
    }
}
