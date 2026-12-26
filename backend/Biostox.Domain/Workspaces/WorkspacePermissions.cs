namespace Biostox.Domain.Workspaces;

/// <summary>What someone may do in a workspace. Its members, roles and plan are managed in Accounts.</summary>
public enum WorkspacePermission
{
    /// <summary>Every role.</summary>
    Read,

    /// <summary>Everyone but Viewers.</summary>
    EditContent,

    /// <summary>Owners and Admins: other people's saved views and API keys.</summary>
    Manage
}

public static class WorkspacePermissions
{
    public static bool Allows(this WorkspaceRole role, WorkspacePermission permission) => permission switch
    {
        WorkspacePermission.Read => true,
        WorkspacePermission.EditContent => role is WorkspaceRole.Owner or WorkspaceRole.Admin or WorkspaceRole.Member,
        WorkspacePermission.Manage => role is WorkspaceRole.Owner or WorkspaceRole.Admin,
        _ => false
    };
}
