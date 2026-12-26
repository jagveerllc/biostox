using Biostox.Domain.Assistant;
using Biostox.Domain.Catalogs;
using Biostox.Domain.Notes;
using Biostox.Domain.Workspaces;
using Biostox.Infrastructure.Intelligence;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Channels;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Workspaces;

/// <summary>
/// Erases a workspace and everything in it. First nobody can open it, then its content goes, and the workspace itself
/// last, so a run that stops halfway is finished by the next one.
/// </summary>
public sealed class WorkspaceEraser(WorkspacesDbContext workspaces, IntelligenceDbContext intelligence, IChannels channels, TimeProvider clock)
{
    public async Task EraseAsync(Guid id, long? revision, CancellationToken cancellationToken)
    {
        await workspaces.LockedAsync(async () =>
        {
            (await workspaces.Workspaces.FirstOrDefaultAsync(w => w.Id == id, cancellationToken))?.Close(clock.GetUtcNow(), revision);
            await workspaces.SaveChangesAsync(cancellationToken);
        }, cancellationToken);

        await intelligence.Follows.Where(f => f.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await intelligence.FeedReviews.Where(f => f.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await intelligence.FeedMarkers.Where(f => f.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await intelligence.SavedViews.Where(v => v.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await intelligence.AlertFeeds.Where(f => f.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await intelligence.RecordCards.Where(c => c.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await intelligence.Set<AssistantRun>().Where(r => r.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await intelligence.Set<AssistantThread>().Where(t => t.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await intelligence.CatalogSuggestions.Where(s => s.WorkspaceId == id && s.Status == CatalogSuggestionStatus.Pending)
            .ExecuteDeleteAsync(cancellationToken);
        // Decided suggestions stay in the curators' history, no longer linked to the workspace.
        await intelligence.CatalogSuggestions.Where(s => s.WorkspaceId == id)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.WorkspaceId, Guid.Empty), cancellationToken);

        await channels.RemoveAsync(id, cancellationToken);
        await workspaces.Briefings.Where(b => b.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await workspaces.WorkspaceMembers.Where(m => m.WorkspaceId == id).ExecuteDeleteAsync(cancellationToken);
        await workspaces.Workspaces.Where(w => w.Id == id).ExecuteDeleteAsync(cancellationToken);
    }
}

public sealed class TeamEraser(WorkspacesDbContext workspaces, WorkspaceEraser eraser) : ITeamEraser
{
    public async Task<IReadOnlyList<string>> ListAsync(string? after, int limit, CancellationToken ct) =>
        await workspaces.Workspaces.Where(w => w.Kind == WorkspaceKind.Team && (after == null || string.Compare(w.ExternalId, after) > 0))
            .OrderBy(w => w.ExternalId).Select(w => w.ExternalId).Take(limit).ToListAsync(ct);

    public async Task EraseAsync(string workspaceId, long? revision, CancellationToken ct)
    {
        var id = await workspaces.Workspaces.Where(w => w.ExternalId == workspaceId).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct);
        if (id is { } found)
            await eraser.EraseAsync(found, revision, ct);
    }
}

/// <summary>
/// Erases a person with their Personal workspace. Their row goes last, because everything else is found through it. Teams
/// keep the views they saved, their notes and the decided suggestions, without saying whose they were.
/// </summary>
public sealed class AccountEraser(WorkspacesDbContext workspaces, IntelligenceDbContext intelligence, WorkspaceEraser eraser) : IAccountEraser
{
    public async Task EraseAsync(string sub, CancellationToken ct)
    {
        if (await workspaces.Users.Where(u => u.Sub == sub).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct) is not { } user)
            return;

        var personal = await workspaces.Workspaces
            .Where(w => w.Kind == WorkspaceKind.Personal && workspaces.WorkspaceMembers.Any(m => m.WorkspaceId == w.Id && m.UserId == user))
            .Select(w => w.Id).ToListAsync(ct);
        foreach (var id in personal)
            await eraser.EraseAsync(id, revision: null, ct);

        await intelligence.Follows.Where(f => f.UserId == user).ExecuteDeleteAsync(ct);
        await intelligence.FeedReviews.Where(f => f.UserId == user).ExecuteDeleteAsync(ct);
        await intelligence.FeedMarkers.Where(f => f.UserId == user).ExecuteDeleteAsync(ct);
        await intelligence.AlertFeeds.Where(f => f.UserId == user).ExecuteDeleteAsync(ct);
        await intelligence.Set<AssistantRun>().Where(r => r.UserId == user).ExecuteDeleteAsync(ct);
        await intelligence.Set<AssistantThread>().Where(t => t.UserId == user).ExecuteDeleteAsync(ct);
        await intelligence.CatalogSuggestions.Where(s => s.SubmittedBy == user && s.Status == CatalogSuggestionStatus.Pending)
            .ExecuteDeleteAsync(ct);
        await intelligence.SavedViews.Where(v => v.CreatedBy == user)
            .ExecuteUpdateAsync(set => set.SetProperty(v => v.CreatedBy, Guid.Empty), ct);
        await intelligence.Set<RecordNote>().Where(n => n.AuthorId == user)
            .ExecuteUpdateAsync(set => set.SetProperty(n => n.AuthorId, Guid.Empty), ct);
        await intelligence.RecordCards.Where(c => c.AssigneeId == user)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.AssigneeId, (Guid?)null), ct);
        await intelligence.RecordCards.Where(c => c.AssigneeId == null && c.Tags.Count == 0 && !c.Notes.Any()).ExecuteDeleteAsync(ct);
        await intelligence.CatalogSuggestions.Where(s => s.SubmittedBy == user)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.SubmittedBy, Guid.Empty), ct);
        await intelligence.CatalogSuggestions.Where(s => s.ReviewedBy == user)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.ReviewedBy, (Guid?)null), ct);
        await intelligence.SubjectNameSuggestions.Where(s => s.ReviewedBy == user)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.ReviewedBy, (Guid?)null), ct);

        await workspaces.Briefings.Where(b => b.CommentBy == user)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.Comment, (string?)null).SetProperty(b => b.CommentBy, (Guid?)null), ct);
        await workspaces.WorkspaceMembers.Where(m => m.UserId == user).ExecuteDeleteAsync(ct);
        await workspaces.Users.Where(u => u.Id == user).ExecuteDeleteAsync(ct);
    }
}
