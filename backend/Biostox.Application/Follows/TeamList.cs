using Biostox.Application.Workspaces;
using Biostox.Domain.Workspaces;

namespace Biostox.Application.Follows;

/// <summary>
/// The list of follows that a team shares, beside each member's own. Everyone in the team gets what it matches in Today,
/// New, Calendar and their feeds and summaries. Members and above change it.
/// </summary>
public static class TeamList
{
    /// <summary>The caller, when they may change the list: their own, or the team's.</summary>
    public static async Task<WorkspaceCaller> RequireListAsync(this WorkspaceAccess access, string sub, string slug, bool team,
        CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(sub, slug, team ? WorkspacePermission.EditContent : WorkspacePermission.Read, cancellationToken);
        return team && caller.Workspace.Kind != WorkspaceKind.Team
            ? throw new RuleException(400, "A Personal workspace has no team list. Follow it for yourself.")
            : caller;
    }

    /// <summary>Whose follows are on the list: the caller's, or nobody's for the team.</summary>
    public static Guid? ListOwner(this WorkspaceCaller caller, bool team) => team ? null : caller.User.Id;
}
