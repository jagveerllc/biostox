using Biostox.Application.Workspaces;
using Biostox.Application.Explore;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// Moves the caller's New marker to <see cref="UpTo"/>, at most the newest development's first-seen time or change's
/// detection time (so a batch still being written shows next time; now while there is none). It never moves backwards: an earlier value leaves
/// it where it is. The answer is the marker as stored.
/// </summary>
public sealed record MarkNewSeen(string Sub, string Slug, DateTimeOffset UpTo) : IRequest<NewSeen>;

public sealed class MarkNewSeenValidator : AbstractValidator<MarkNewSeen>
{
    public MarkNewSeenValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
        RuleFor(c => c.UpTo).Must(t => t.Year >= 2000).WithMessage("Give the time New was read up to.");
    }
}

public sealed class MarkNewSeenHandler(WorkspaceAccess access, IFollowStore store, TimeProvider clock) : IRequestHandler<MarkNewSeen, NewSeen>
{
    public async Task<NewSeen> Handle(MarkNewSeen request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var now = clock.GetUtcNow().ToUniversalTime();
        var upTo = request.UpTo.ToUniversalTime();
        var stored = await store.AdvanceSeenAsync(caller.Workspace.Id, caller.User.Id, upTo, now, cancellationToken);
        return new NewSeen(stored);
    }
}
