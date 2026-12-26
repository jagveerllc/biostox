using Biostox.Domain.Workspaces;
using Jagveer.Platform.Runtime.Workspaces;
using MediatR;

namespace Biostox.Application.Workspaces;

/// <summary>The caller's workspaces: Personal first, then Teams by name.</summary>
public sealed record ListWorkspaces(string Sub) : IRequest<IReadOnlyList<WorkspaceView>>;

/// <summary>What <c>Workspaces</c> of <c>@jagveerllc/platform</c> reads.</summary>
public sealed record WorkspaceView(
    Guid Id, string ExternalId, string Slug, string Name, WorkspaceKind Kind, WorkspaceRole Role, PlanView Entitlements);

public sealed record PlanView(string Tier, IReadOnlyList<string> Features, IReadOnlyDictionary<string, int?> Limits, bool Included);

public sealed class ListWorkspacesHandler(IWorkspaceStore store, TimeProvider clock)
    : IRequestHandler<ListWorkspaces, IReadOnlyList<WorkspaceView>>
{
    public async Task<IReadOnlyList<WorkspaceView>> Handle(ListWorkspaces request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return (await store.MembershipsAsync(request.Sub, cancellationToken))
            .OrderBy(m => m.Workspace.Kind).ThenBy(m => m.Workspace.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Workspace.Slug, StringComparer.Ordinal)
            .Select(m => View(m, WorkspaceEntitlements.Read(m.Workspace.Plan, now)))
            .ToList();
    }

    private static WorkspaceView View(WorkspaceMembership membership, WorkspaceEntitlements plan)
    {
        var workspace = membership.Workspace;
        return new(workspace.Id, workspace.ExternalId, workspace.Slug, workspace.Name, workspace.Kind, membership.Role,
            new(plan.Tier, plan.Features.Order(StringComparer.Ordinal).ToList(), plan.Limits, plan.Included));
    }
}
