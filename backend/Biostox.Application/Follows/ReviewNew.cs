using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>Review one arrival or a record's changes only through the timestamp on its displayed card.</summary>
public sealed record ReviewNew(string Sub, string Slug, string Id, string Kind, DateTimeOffset UpTo) : IRequest<NewReviewed>;

public sealed record NewReviewed(string Id, string Kind, DateTimeOffset UpTo);

public sealed class ReviewNewValidator : AbstractValidator<ReviewNew>
{
    public ReviewNewValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
        RuleFor(c => c.Id).NotEmpty().Matches(GetDevelopment.IdPattern());
        RuleFor(c => c.Kind).Must(k => k is "arrival" or "change").WithMessage("Choose arrival or change.");
        RuleFor(c => c.UpTo).Must(t => t.Year >= 2000).WithMessage("Give the timestamp on the entry.");
    }
}

public sealed class ReviewNewHandler(WorkspaceAccess access, IFollowStore store) : IRequestHandler<ReviewNew, NewReviewed>
{
    public async Task<NewReviewed> Handle(ReviewNew request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        if (!await store.ReviewAsync(caller.Workspace.Id, caller.User.Id, request.Id, request.Kind == "change", request.UpTo, cancellationToken))
            throw new RuleException(404, "New entry not found");
        return new NewReviewed(request.Id, request.Kind, request.UpTo);
    }
}
