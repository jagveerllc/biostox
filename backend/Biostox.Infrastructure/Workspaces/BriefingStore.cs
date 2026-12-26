using Biostox.Application.Follows;
using Biostox.Domain.Workspaces;
using Jagveer.Platform.Runtime.Channels;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Biostox.Infrastructure.Workspaces;

public sealed class BriefingStore(WorkspacesDbContext db) : IBriefingStore
{
    public async Task<IReadOnlyCollection<string>> EventsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        await db.Set<Channel>().Where(c => c.OwnerId == workspaceId && c.Enabled).Select(c => c.Events).FirstOrDefaultAsync(cancellationToken) ?? [];

    public async Task<Briefing> GetAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        await db.Briefings.FindAsync([workspaceId], cancellationToken) ?? db.Briefings.Add(new Briefing(workspaceId)).Entity;

    public async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false; // Both were the workspace's first.
        }
    }
}
