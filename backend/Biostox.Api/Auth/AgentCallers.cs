using System.Security.Claims;
using Biostox.Application.Tools;
using Biostox.Application.Workspaces;
using Biostox.Domain.Workspaces;

namespace Biostox.Api.Auth;

/// <summary>
/// Who an API key or a connected assistant acts for in this request. It opens one workspace, and only while its person is
/// a member and the plan includes agents.
/// </summary>
internal sealed class AgentCallers(WorkspaceAccess access)
{
    /// <summary>Set for every request of a key or a connection before its endpoint runs.</summary>
    public ToolCaller? Current { get; private set; }

    public static async Task RequireAsync(HttpContext context, RequestDelegate next)
    {
        if (context.User.AgentId() is not null)
        {
            var callers = context.RequestServices.GetRequiredService<AgentCallers>();
            var caller = callers.Current = await callers.ReadAsync(context.User, context.RequestAborted);
            if (context.GetRouteValue("slug") is string slug && slug != caller.WorkspaceSlug)
                throw new RuleException(StatusCodes.Status404NotFound, "Workspace not found.");
        }
        await next(context);
    }

    private async Task<ToolCaller> ReadAsync(ClaimsPrincipal agent, CancellationToken ct)
    {
        var (user, workspace, role, plan) = await access.RequireExternalAsync(agent.Sub(), agent.AgentWorkspaceId()!, ct);
        plan.RequireAgents();
        return new ToolCaller(user.Sub, user.Id, workspace.Id, workspace.Slug, ScopesOf(agent, role),
            agent.IsKey() ? ToolClient.ApiKey : ToolClient.Connection, agent.IsKey() ? Guid.Parse(agent.AgentId()!) : null,
            IsTeam: workspace.Kind == WorkspaceKind.Team);
    }

    /// <summary>Every key and every connection may read. Only a connection may save views.</summary>
    private static ToolScope ScopesOf(ClaimsPrincipal agent, WorkspaceRole role)
    {
        var scopes = ToolScope.Read;
        if (agent.HasScope(ApiKeyRules.Follow) || agent.HasScope(AssistantAdmission.Follow))
            scopes |= ToolScope.Follow;
        if (agent.HasScope(AssistantAdmission.Views) && role.Allows(WorkspacePermission.EditContent))
            scopes |= ToolScope.Views;
        return scopes;
    }
}
