using Biostox.Application.Notes;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Notes;
using Biostox.Infrastructure.Intelligence;
using Jagveer.Platform.Contracts.Problems;
using Jagveer.Platform.Runtime.Database;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Notes;

public sealed class NoteStore(IntelligenceDbContext db, TimeProvider clock) : INoteStore
{
    private const int CardLimitLockClass = 0x4258_0013;
    private static readonly ListOrder<Noted> ChangedLast = ListOrder<Noted>.ByDescending(n => n.Card.UpdatedAt).ThenBy(n => n.Card.DevelopmentId);

    public async Task<RecordCard?> CardAsync(Guid workspaceId, string developmentId, CancellationToken cancellationToken)
    {
        if (await Card(workspaceId, developmentId).AsNoTracking().SingleOrDefaultAsync(cancellationToken) is { } card)
            return card;
        return await db.Developments.AnyAsync(d => d.Id == developmentId, cancellationToken)
            ? new RecordCard(workspaceId, developmentId, clock.GetUtcNow())
            : null;
    }

    public Task<RecordCard> ChangeAsync(Guid workspaceId, string developmentId, Action<RecordCard> change, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // Holds the card until the end, also when two people start it at once.
            var held = await db.Database.ExecuteSqlAsync($"""
                INSERT INTO "RecordCards" ("WorkspaceId", "DevelopmentId", "Tags", "UpdatedAt")
                SELECT {workspaceId}, "Id", ARRAY[]::text[], {clock.GetUtcNow()} FROM "Developments" WHERE "Id" = {developmentId}
                ON CONFLICT ("WorkspaceId", "DevelopmentId") DO UPDATE SET "UpdatedAt" = "RecordCards"."UpdatedAt"
                """, cancellationToken);
            if (held == 0)
                throw new RuleException(404, "Development not found");
            var card = await Card(workspaceId, developmentId).SingleAsync(cancellationToken);
            var wasEmpty = card.IsEmpty;
            change(card);
            if (card.IsEmpty)
                db.Remove(card);
            else if (wasEmpty)
            {
                // Only new cards compete for a slot. The count includes our own insert and, once the
                // workspace lock is held, any other writer that just claimed the last slot.
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({CardLimitLockClass}, {workspaceId.GetHashCode()})", cancellationToken);
                if (await db.RecordCards.CountAsync(c => c.WorkspaceId == workspaceId, cancellationToken) > RecordCard.MaxPerWorkspace)
                    throw new RuleException(409, $"A workspace keeps notes on at most {RecordCard.MaxPerWorkspace} records.");
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return card;
        });

    public async Task<NotedRecords> ListAsync(Guid workspaceId, Guid? assigneeId, string? tag, string? cursor, int? limit, CancellationToken cancellationToken)
    {
        var all = db.RecordCards.AsNoTracking().Where(c => c.WorkspaceId == workspaceId);
        var matching = all;
        if (assigneeId is { } assignee)
            matching = matching.Where(c => c.AssigneeId == assignee);
        if (tag is not null)
            matching = matching.Where(c => c.Tags.Contains(tag));
        var page = await ChangedLast.PageAsync(
            matching.Join(db.Developments, card => card.DevelopmentId, record => record.Id, (card, record) => new Noted { Card = card, Record = record }),
            n => new NotedRecordRow(n.Record.Id, n.Record.Kind, n.Record.Title, n.Record.EventDate, n.Card, n.Card.Notes.Count,
                n.Card.Notes.OrderByDescending(note => note.CreatedAt).FirstOrDefault()),
            cursor, limit, cancellationToken);
        var tags = await all.SelectMany(c => c.Tags).GroupBy(t => t).Select(g => new { Tag = g.Key, Count = g.Count() })
            .OrderByDescending(t => t.Count).ThenBy(t => t.Tag).ToListAsync(cancellationToken);
        return new NotedRecords(page, tags.Select(t => new TagCount(t.Tag, t.Count)).ToList(),
            await all.Where(c => c.AssigneeId != null).Select(c => c.AssigneeId!.Value).Distinct().ToListAsync(cancellationToken));
    }

    public IAsyncEnumerable<KeptRecord> RecordsAsync(Guid workspaceId) =>
        (from card in db.RecordCards.AsNoTracking()
            join record in db.Developments on card.DevelopmentId equals record.Id
            where card.WorkspaceId == workspaceId
            orderby card.UpdatedAt descending, card.DevelopmentId
            select new KeptRecord(record.Id, record.Kind, record.Title, record.EventDate, record.Url, card.AssigneeId, card.Tags, card.UpdatedAt))
        .AsAsyncEnumerable();

    public IAsyncEnumerable<RecordNote> NotesAsync(Guid workspaceId) =>
        db.RecordCards.AsNoTracking().Where(c => c.WorkspaceId == workspaceId).SelectMany(c => c.Notes)
            .OrderBy(n => n.CreatedAt).ThenBy(n => n.Id).AsAsyncEnumerable();

    public async Task<IReadOnlyList<Guid>> PeopleAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var cards = db.RecordCards.AsNoTracking().Where(c => c.WorkspaceId == workspaceId);
        return await cards.Where(c => c.AssigneeId != null).Select(c => c.AssigneeId!.Value)
            .Union(cards.SelectMany(c => c.Notes).Select(n => n.AuthorId)).ToListAsync(cancellationToken);
    }

    private IQueryable<RecordCard> Card(Guid workspaceId, string developmentId) =>
        db.RecordCards.Include(c => c.Notes.OrderBy(n => n.CreatedAt)).Where(c => c.WorkspaceId == workspaceId && c.DevelopmentId == developmentId);

    private sealed class Noted
    {
        public required RecordCard Card { get; init; }
        public required Development Record { get; init; }
    }
}
