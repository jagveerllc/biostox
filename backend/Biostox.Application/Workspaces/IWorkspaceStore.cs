using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;

namespace Biostox.Application.Workspaces;

public sealed record WorkspaceMembership(User User, Workspace Workspace, WorkspaceRole Role);

/// <summary>
/// The people who signed in and the workspaces they are in, as Accounts last said. A closed workspace has no members.
/// </summary>
public interface IWorkspaceStore
{
    Task<User?> UserAsync(string sub, CancellationToken cancellationToken);

    Task<User?> UserAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>What to call people. Someone who is gone has no entry.</summary>
    Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>The same by their IDs in Accounts.</summary>
    Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyCollection<string> subs, CancellationToken cancellationToken);

    /// <summary>Everyone in it who signed in here, the Owner and Admins first.</summary>
    Task<IReadOnlyList<Guid>> MemberIdsAsync(Guid workspaceId, CancellationToken cancellationToken);

    Task<WorkspaceMembership?> MembershipAsync(string sub, string slug, CancellationToken cancellationToken);

    Task<WorkspaceMembership?> MembershipAsync(string sub, Guid workspaceId, CancellationToken cancellationToken);

    Task<IReadOnlyList<WorkspaceMembership>> MembershipsAsync(string sub, CancellationToken cancellationToken);
}
