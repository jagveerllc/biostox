using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Jagveer.Platform.Runtime.SignIn;
using Jagveer.Platform.Runtime.Workspaces;

namespace Biostox.Application.Workspaces;

/// <summary>A member of a workspace, once every check passed.</summary>
public sealed record WorkspaceCaller(User User, Workspace Workspace, WorkspaceRole Role, WorkspaceEntitlements Plan);

/// <summary>
/// The check every handler starts with. A workspace the person isn't a member of is not found, so nobody can tell it from
/// one that doesn't exist. Then the workspace has to include Biostox, and the role has to allow the action.
/// </summary>
public sealed class WorkspaceAccess(IWorkspaceStore store, WorkspaceRefresh refresh, TimeProvider clock)
{
    public Task<WorkspaceCaller> RequireAsync(string sub, string slug, CancellationToken cancellationToken) =>
        RequireAsync(sub, slug, WorkspacePermission.Read, cancellationToken);

    public async Task<WorkspaceCaller> RequireAsync(string sub, string slug, WorkspacePermission permission, CancellationToken cancellationToken) =>
        Check(await store.MembershipAsync(sub, slug, cancellationToken), permission);

    public async Task<WorkspaceCaller> RequireAsync(string sub, Guid workspaceId, CancellationToken cancellationToken) =>
        Check(await store.MembershipAsync(sub, workspaceId, cancellationToken), WorkspacePermission.Read);

    /// <param name="externalId">The workspace's ID in Accounts, which an API key or a connected assistant has.</param>
    public async Task<WorkspaceCaller> RequireExternalAsync(string sub, string externalId, CancellationToken cancellationToken) =>
        Check((await store.MembershipsAsync(sub, cancellationToken)).FirstOrDefault(m => m.Workspace.ExternalId == externalId), WorkspacePermission.Read);

    /// <summary>For work nobody is signed in for, such as reading a private feed: asks Accounts first.</summary>
    /// <exception cref="AccountsUnavailableException">503</exception>
    public async Task<WorkspaceCaller> RequireNowAsync(Guid userId, Guid workspaceId, CancellationToken cancellationToken)
    {
        var user = await store.UserAsync(userId, cancellationToken) ?? throw NotFound();
        await refresh.RefreshAsync(user.Sub, cancellationToken);
        return await RequireAsync(user.Sub, workspaceId, cancellationToken);
    }

    /// <summary>The same for every workspace the person can read. Empty for someone who never signed in here.</summary>
    /// <exception cref="AccountsUnavailableException">503</exception>
    public async Task<IReadOnlyList<WorkspaceCaller>> ReadableNowAsync(string sub, CancellationToken cancellationToken)
    {
        if (await store.UserAsync(sub, cancellationToken) is null)
            return [];
        await refresh.RefreshAsync(sub, cancellationToken);
        return [.. (await store.MembershipsAsync(sub, cancellationToken))
            .Select(m => new WorkspaceCaller(m.User, m.Workspace, m.Role, WorkspaceEntitlements.Read(m.Workspace.Plan, clock.GetUtcNow())))
            .Where(caller => caller.Plan.Included)];
    }

    private WorkspaceCaller Check(WorkspaceMembership? membership, WorkspacePermission permission)
    {
        if (membership is not var (user, workspace, role))
            throw NotFound();
        var plan = WorkspaceEntitlements.Read(workspace.Plan, clock.GetUtcNow());
        plan.RequireIncluded();
        if (!role.Allows(permission))
            throw new RuleException(403, permission == WorkspacePermission.EditContent
                ? "Viewers can't change content in this workspace."
                : "Only Owners and Admins can do this.");
        return new WorkspaceCaller(user, workspace, role, plan);
    }

    private static RuleException NotFound() => new(404, "Workspace not found.");
}

/// <summary>What Biostox asks a plan for. The catalog in Accounts has the same names under <c>products.biostox</c>.</summary>
public static class PlanFeatures
{
    public const string Ai = "ai";
    public const string Agents = "agents";

    public static void RequireAi(this WorkspaceEntitlements plan) =>
        plan.RequireFeature(Ai, "AI features aren't included in this workspace's plan.");

    public static void RequireAgents(this WorkspaceEntitlements plan) =>
        plan.RequireFeature(Agents, "API keys and assistants aren't included in this workspace's plan.");
}
