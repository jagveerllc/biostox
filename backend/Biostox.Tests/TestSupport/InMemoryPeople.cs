using Biostox.Application.Workspaces;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.SignIn;

namespace Biostox.Tests.TestSupport;

/// <summary>People and workspaces for API tests without a database.</summary>
public sealed class InMemoryPeople : IWorkspaceStore, ISignInStore, IDeletedAccounts
{
    private readonly List<WorkspaceMembership> _memberships = [];

    public List<User> Users { get; } = [];

    public IEnumerable<Workspace> Workspaces => _memberships.Select(m => m.Workspace).Distinct();

    public Task SaveAsync(SignedInPerson person, SignedInWorkspaces? workspaces, CancellationToken ct)
    {
        if (Users.All(u => u.Sub != person.Sub))
            Users.Add(new User(person.Sub, person.Name));
        return workspaces is null ? Task.CompletedTask : SaveWorkspacesAsync(person.Sub, workspaces, ct);
    }

    public Task SaveWorkspacesAsync(string sub, SignedInWorkspaces workspaces, CancellationToken ct)
    {
        var user = Users.Single(u => u.Sub == sub);
        _memberships.RemoveAll(m => m.User == user);
        foreach (var entry in workspaces.Entries)
        {
            var workspace = Workspaces.FirstOrDefault(w => w.ExternalId == entry.Id) ?? new Workspace(entry.Id,
                Enum.Parse<WorkspaceKind>(entry.Kind, ignoreCase: true), entry.Slug, entry.Name, entry.Entitlements.Serialize(), entry.Revision);
            _memberships.Add(new(user, workspace, Enum.Parse<WorkspaceRole>(entry.Role)));
        }
        return Task.CompletedTask;
    }

    public Task<bool> ContainsAsync(string sub, CancellationToken ct) => Task.FromResult(false);

    public Task<User?> UserAsync(string sub, CancellationToken cancellationToken) => Task.FromResult(Users.FirstOrDefault(u => u.Sub == sub));

    public Task<User?> UserAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Users.FirstOrDefault(u => u.Id == id));

    public Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, string>>(Users.Where(u => userIds.Contains(u.Id)).ToDictionary(u => u.Id, u => u.Name!));

    public Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyCollection<string> subs, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(Users.Where(u => subs.Contains(u.Sub)).ToDictionary(u => u.Sub, u => u.Name!));

    public Task<IReadOnlyList<Guid>> MemberIdsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(_memberships.Where(m => m.Workspace.Id == workspaceId).Select(m => m.User.Id).ToList());

    public async Task<WorkspaceMembership?> MembershipAsync(string sub, string slug, CancellationToken cancellationToken) =>
        (await MembershipsAsync(sub, cancellationToken)).FirstOrDefault(m => m.Workspace.Slug == slug);

    public async Task<WorkspaceMembership?> MembershipAsync(string sub, Guid workspaceId, CancellationToken cancellationToken) =>
        (await MembershipsAsync(sub, cancellationToken)).FirstOrDefault(m => m.Workspace.Id == workspaceId);

    public Task<IReadOnlyList<WorkspaceMembership>> MembershipsAsync(string sub, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WorkspaceMembership>>(_memberships.Where(m => m.User.Sub == sub).ToList());
}
