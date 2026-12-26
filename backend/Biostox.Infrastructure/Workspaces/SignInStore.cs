using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Jagveer.Platform.Contracts.Problems;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.SignIn;
using Jagveer.Platform.Runtime.Workspaces;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Workspaces;

/// <summary>Keeps the people here and their workspaces as Accounts last said.</summary>
public sealed class SignInStore(WorkspacesDbContext db) : ISignInStore
{
    public async Task SaveAsync(SignedInPerson person, SignedInWorkspaces? workspaces, CancellationToken ct)
    {
        // This runs before every request, and nearly every time nothing is new.
        var stored = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Sub == person.Sub, ct);
        if (stored is not null && (person.Name ?? stored.Name) == stored.Name && (workspaces is null || workspaces.IssuedAt <= stored.WorkspacesIssuedAt))
            return;

        await db.LockedAsync(async () =>
        {
            // They may have been deleted while this waited for the lock, and nothing may bring them back.
            if (await db.Set<DeletedAccount>().AnyAsync(d => d.Subject == person.Sub, ct))
                throw new AccountDeletedException();
            var user = await db.Users.FirstOrDefaultAsync(u => u.Sub == person.Sub, ct);
            if (user is null)
                db.Users.Add(user = new User(person.Sub, person.Name));
            user.Rename(person.Name);
            if (workspaces is not null)
                await TakeAsync(user, workspaces, ct);
            await db.SaveChangesAsync(ct);
        }, ct);
    }

    public Task SaveWorkspacesAsync(string sub, SignedInWorkspaces workspaces, CancellationToken ct) =>
        db.LockedAsync(async () =>
        {
            if (await db.Users.FirstOrDefaultAsync(u => u.Sub == sub, ct) is not { } user)
                return;
            await TakeAsync(user, workspaces, ct);
            await db.SaveChangesAsync(ct);
        }, ct);

    private async Task TakeAsync(User user, SignedInWorkspaces list, CancellationToken ct)
    {
        if (!user.TakeWorkspaces(list.IssuedAt))
            return;
        var ids = list.Entries.Select(e => e.Id).ToList();
        var workspaces = await db.Workspaces.Where(w => ids.Contains(w.ExternalId)).ToDictionaryAsync(w => w.ExternalId, ct);
        var members = await db.WorkspaceMembers.Where(m => m.UserId == user.Id).ToDictionaryAsync(m => m.WorkspaceId, ct);
        foreach (var entry in list.Entries)
        {
            if (!workspaces.TryGetValue(entry.Id, out var workspace))
                db.Workspaces.Add(workspace = new Workspace(entry.Id, Enum.Parse<WorkspaceKind>(entry.Kind, ignoreCase: true),
                    entry.Slug, entry.Name, entry.Entitlements.Serialize(), entry.Revision));
            if (workspace.ClosedAt is not null)
            {
                members.Remove(workspace.Id);
                continue;
            }
            workspace.Update(entry.Slug, entry.Name, entry.Entitlements.Serialize(), entry.Revision);
            var role = Enum.Parse<WorkspaceRole>(entry.Role);
            if (members.Remove(workspace.Id, out var member))
                member.SetRole(role);
            else
                db.WorkspaceMembers.Add(new WorkspaceMember(workspace.Id, user.Id, role));
        }

        // What is left are workspaces they are no longer in.
        db.WorkspaceMembers.RemoveRange(members.Values);
    }
}

internal static class MembershipLock
{
    /// <summary>
    /// Runs a change of people, workspaces and memberships in a transaction of its own, one at a time: two of someone's
    /// requests can bring the same new workspace, and one of theirs can arrive while it is being erased.
    /// </summary>
    public static Task LockedAsync(this WorkspacesDbContext db, Func<Task> change, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(0x42580001, 0)", cancellationToken);
            await change();
            await transaction.CommitAsync(cancellationToken);
            db.ChangeTracker.Clear();
        });
}
