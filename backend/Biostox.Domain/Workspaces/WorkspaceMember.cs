namespace Biostox.Domain.Workspaces;

/// <summary>A person's membership of a workspace, with their role.</summary>
public sealed class WorkspaceMember
{
    private WorkspaceMember() { } // For EF Core

    public WorkspaceMember(Guid workspaceId, Guid userId, WorkspaceRole role)
    {
        WorkspaceId = workspaceId;
        UserId = userId;
        Role = role;
    }

    public Guid WorkspaceId { get; private set; }
    public Guid UserId { get; private set; }
    public WorkspaceRole Role { get; private set; }

    public void SetRole(WorkspaceRole role) => Role = role;
}
