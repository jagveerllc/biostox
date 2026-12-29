using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Biostox.Application.Catalogs;
using Biostox.Domain.Catalogs;
using Biostox.Infrastructure.Intelligence;
using Jagveer.Platform.Contracts;
using Jagveer.Platform.Runtime.Database;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Catalogs;

/// <summary>
/// Suggestions and their review. The daily limit is counted under a per-person advisory lock so concurrent
/// submissions can't pass it; an approval takes the catalog write lock and the suggestion's row lock, so a
/// suggestion is reviewed once and a tool is listed once.
/// </summary>
public sealed class CatalogSuggestionStore(IntelligenceDbContext db) : ICatalogSuggestionStore
{
    private static readonly ListOrder<CatalogSuggestion> Newest =
        ListOrder<CatalogSuggestion>.ByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id);

    public Task<CatalogSuggestionView> SubmitAsync(NewCatalogSuggestion suggestion, int dailyLimit, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended({0}, 0))",
                ["biostox:catalog-suggestions:" + suggestion.SubmittedBy.ToString("N")], cancellationToken);
            var since = now.AddDays(-1);
            var recent = await db.CatalogSuggestions.CountAsync(s => s.SubmittedBy == suggestion.SubmittedBy && s.CreatedAt > since, cancellationToken);
            if (recent >= dailyLimit)
                throw SuggestionLimitException.Of(dailyLimit);
            var row = CatalogSuggestion.Submit(suggestion.WorkspaceId, suggestion.SubmittedBy, suggestion.Name, suggestion.Url,
                suggestion.CatalogId, suggestion.Description, now);
            db.CatalogSuggestions.Add(row);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return View(row);
        });

    public async Task<ListPage<CatalogSuggestionView>> PageAsync(string status, string? cursor, int? limit, CancellationToken cancellationToken) =>
        (await Newest.PageAsync(db.CatalogSuggestions.AsNoTracking().Where(s => s.Status == status), cursor, limit, cancellationToken)).Select(View);

    public Task<CatalogItemView?> ApproveAsync(Guid id, CatalogApproval approval, Guid reviewer, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // A delegated action already owns a transaction that also records the replay receipt.
            if (db.Database.CurrentTransaction == null) db.ChangeTracker.Clear();
            await using var transaction = db.Database.CurrentTransaction == null
                ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
            await CatalogRows.LockAsync(db, cancellationToken);
            var suggestion = await LockedAsync(id, cancellationToken);
            if (suggestion is null)
                return null;
            if (!suggestion.IsPending)
                throw new SuggestionReviewedException(suggestion.Status);

            var name = approval.Name.Length > 0 ? approval.Name : suggestion.Name;
            var description = approval.Description.Length > 0 ? approval.Description : suggestion.Description;
            if (await CatalogRows.SameToolAsync(db, suggestion.Url, name, [approval.CatalogId], cancellationToken) is { } existing)
                throw CatalogItemExistsException.For(existing);

            var itemId = await NewIdAsync(name, suggestion.Url, cancellationToken);
            var sources = CatalogRows.Sources([new CatalogSourceView($"{name} — website", suggestion.Url,
                now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))]);
            var entry = CatalogEntry.Create(itemId, name, description, suggestion.Url, approval.Organization, approval.License, sources,
                CatalogOrigins.Suggestion, now, [(approval.CatalogId, approval.Tags)]);
            db.CatalogItems.Add(entry);
            suggestion.Approve(reviewer, itemId, now);
            await db.SaveChangesAsync(cancellationToken);
            if (transaction != null) await transaction.CommitAsync(cancellationToken);
            return CatalogRows.View(entry, curator: true);
        });

    public Task<CatalogSuggestionView?> RejectAsync(Guid id, string? note, Guid reviewer, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            // A delegated action already owns a transaction that also records the replay receipt.
            if (db.Database.CurrentTransaction == null) db.ChangeTracker.Clear();
            await using var transaction = db.Database.CurrentTransaction == null
                ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
            var suggestion = await LockedAsync(id, cancellationToken);
            if (suggestion is null)
                return null;
            if (!suggestion.IsPending)
                throw new SuggestionReviewedException(suggestion.Status);
            suggestion.Reject(reviewer, note, now);
            await db.SaveChangesAsync(cancellationToken);
            if (transaction != null) await transaction.CommitAsync(cancellationToken);
            return View(suggestion);
        });

    private async Task<CatalogSuggestion?> LockedAsync(Guid id, CancellationToken cancellationToken) =>
        (await db.CatalogSuggestions.FromSqlInterpolated($"""SELECT * FROM "CatalogSuggestions" WHERE "Id" = {id} FOR UPDATE""")
            .ToListAsync(cancellationToken)).SingleOrDefault();

    /// <summary>A readable id from the name (<c>my-tool</c>), made unique with a suffix from the website when taken.</summary>
    private async Task<string> NewIdAsync(string name, string website, CancellationToken cancellationToken)
    {
        var slug = Slug(name);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(CatalogIdentity.Website(website))));
        foreach (var candidate in new[] { slug, $"{slug}-{hash[..6]}", $"{slug}-{hash[..12]}", $"{slug}-{Guid.NewGuid():N}" })
            if (!await db.CatalogItems.AnyAsync(x => x.Id == candidate, cancellationToken))
                return candidate;
        throw new InvalidOperationException("No free catalog id.");
    }

    internal static string Slug(string name)
    {
        var text = new StringBuilder();
        foreach (var c in name.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
                text.Append(c);
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && text.Length > 0 && text[^1] != '-')
                text.Append('-');
        }
        var slug = text.ToString().Trim('-');
        slug = slug.Length <= 80 ? slug : slug[..80].TrimEnd('-');
        return slug.Length > 0 ? slug : "entry";
    }

    private static CatalogSuggestionView View(CatalogSuggestion s) =>
        new(s.Id, s.Name, s.Url, s.CatalogId, s.Description, s.Status, s.CreatedAt, s.ReviewedAt, s.Note, s.ItemId);
}
