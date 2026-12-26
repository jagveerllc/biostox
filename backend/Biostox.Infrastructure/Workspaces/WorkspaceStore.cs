using Biostox.Application.Workspaces;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Workspaces;

public sealed class WorkspaceStore(WorkspacesDbContext db) : IWorkspaceStore
{
    public Task<User?> UserAsync(string sub, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Sub == sub, cancellationToken);

    public Task<User?> UserAsync(Guid id, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        return await db.Users.Where(u => ids.Contains(u.Id) && u.Name != null)
            .ToDictionaryAsync(u => u.Id, u => u.Name!, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyCollection<string> subs, CancellationToken cancellationToken) =>
        await db.Users.Where(u => subs.Contains(u.Sub) && u.Name != null).ToDictionaryAsync(u => u.Sub, u => u.Name!, cancellationToken);

    public async Task<IReadOnlyList<Guid>> MemberIdsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        await db.WorkspaceMembers.Where(m => m.WorkspaceId == workspaceId)
            .OrderBy(m => m.Role == WorkspaceRole.Owner ? 0 : m.Role == WorkspaceRole.Admin ? 1 : 2).ThenBy(m => m.UserId)
            .Select(m => m.UserId).ToListAsync(cancellationToken);

    // Two of someone's workspaces share a slug only while one of them still has a name that Accounts gave away since.
    public Task<WorkspaceMembership?> MembershipAsync(string sub, string slug, CancellationToken cancellationToken) =>
        Memberships(sub, db.Workspaces.Where(w => w.Slug == slug)).FirstOrDefaultAsync(cancellationToken);

    public Task<WorkspaceMembership?> MembershipAsync(string sub, Guid workspaceId, CancellationToken cancellationToken) =>
        Memberships(sub, db.Workspaces.Where(w => w.Id == workspaceId)).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<WorkspaceMembership>> MembershipsAsync(string sub, CancellationToken cancellationToken) =>
        await Memberships(sub, db.Workspaces).ToListAsync(cancellationToken);

    private IQueryable<WorkspaceMembership> Memberships(string sub, IQueryable<Workspace> workspaces) =>
        from user in db.Users.AsNoTracking()
        join member in db.WorkspaceMembers on user.Id equals member.UserId
        join workspace in workspaces on member.WorkspaceId equals workspace.Id
        where user.Sub == sub && workspace.ClosedAt == null
        orderby workspace.Id
        select new WorkspaceMembership(user, workspace, member.Role);
}
