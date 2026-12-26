namespace Biostox.Domain.Workspaces;

/// <summary>The same four roles as in Accounts. <see cref="WorkspacePermissions"/> says what each may do here.</summary>
public enum WorkspaceRole
{
    Owner,
    Admin,
    Member,
    Viewer
}

public enum WorkspaceKind
{
    /// <summary>One person's own.</summary>
    Personal,

    Team
}
