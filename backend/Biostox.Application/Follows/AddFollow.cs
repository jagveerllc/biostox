using Biostox.Application.Workspaces;
using Biostox.Application.Explore;
using Biostox.Application.Programs;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// Follows a structure, subject, company, domain, program or saved view of this workspace, or watches one development.
/// It goes on the caller's own list, which a Viewer has too, or with <see cref="Team"/> on the team's.
/// Following something already on the list returns that follow. The target must exist (400 <c>follow-target</c>).
/// </summary>
public sealed record AddFollow(string Sub, string Slug, string Kind, string TargetId, bool Team = false) : IRequest<FollowView>;

public sealed class AddFollowValidator : AbstractValidator<AddFollow>
{
    public AddFollowValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
        RuleFor(c => c.Kind).Must(FollowKind.IsKnown)
            .WithMessage($"Follow one of: {string.Join(", ", FollowKind.All)}.");
        RuleFor(c => c.TargetId).NotEmpty().MaximumLength(Follow.MaxTargetIdLength);
    }
}

public sealed class AddFollowHandler(WorkspaceAccess access, IFollowStore store, TimeProvider clock) : IRequestHandler<AddFollow, FollowView>
{
    public async Task<FollowView> Handle(AddFollow request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireListAsync(request.Sub, request.Slug, request.Team, cancellationToken);
        var (targetId, label) = await TargetAsync(caller.Workspace.Id, request.Kind, request.TargetId.Trim(), cancellationToken)
                                ?? throw FollowTargetException.For(request.Kind);
        var owner = caller.ListOwner(request.Team);
        var follow = Follow.Create(caller.Workspace.Id, owner, request.Kind, targetId, label, clock.GetUtcNow());
        return FollowView.From((await store.AddFollowsAsync(caller.Workspace.Id, owner, [follow], cancellationToken)).Single());
    }

    /// <summary>How a follow of a company is named: "MRNA · Moderna, Inc."</summary>
    internal static string CompanyLabel(string symbol, string name) => $"{symbol} · {name}";

    /// <summary>The target's canonical id and display label, or null when it doesn't exist (in this workspace, for a view).</summary>
    private async Task<(string Id, string Label)?> TargetAsync(Guid workspaceId, string kind, string id, CancellationToken cancellationToken)
    {
        switch (kind)
        {
            case FollowKind.Structure:
                return ExploreTaxonomy.Structures.FirstOrDefault(s => s.Id == id) is { } structure ? (structure.Id, structure.Label) : null;
            case FollowKind.Domain:
                return BiotechTaxonomy.Domains.FirstOrDefault(d => d.Id == id) is { } domain ? (domain.Id, domain.Name) : null;
            case FollowKind.Subject:
                return ExploreFilterRules.SubjectId().IsMatch(id) ? await StoredAsync() : null;
            case FollowKind.Company:
                return ExploreFilterRules.Symbol().IsMatch(id) && await StoredAsync() is { } company
                    ? (id, CompanyLabel(id, company.Label))
                    : null;
            case FollowKind.Program:
                return ProgramRegistry.Find(id) is { } program ? (program.Id, program.Name) : null;
            case FollowKind.Development:
                return GetDevelopment.IdPattern().IsMatch(id) ? await StoredAsync() : null;
            default:
                return Guid.TryParse(id, out var viewId) && await store.ViewAsync(workspaceId, viewId, cancellationToken) is { } view
                    ? (view.Id.ToString(), view.Name)
                    : null;
        }

        async Task<(string Id, string Label)?> StoredAsync() =>
            (await store.TargetsAsync(kind, [id], cancellationToken)).TryGetValue(id, out var target) ? (target.TargetId, target.Label) : null;
    }
}
