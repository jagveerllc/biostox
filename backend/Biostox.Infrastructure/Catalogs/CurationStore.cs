using System.Security.Cryptography;
using System.Text.Json;
using Biostox.Application.Catalogs;
using Biostox.Infrastructure.Intelligence;
using Jagveer.Platform.Contracts;
using Jagveer.Platform.Contracts.Problems;
using Jagveer.Platform.Runtime.Database;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Catalogs;

public sealed class CurationStore(IntelligenceDbContext db) : ICurationStore
{
    private sealed record Row(string Id, string Revision, string Name, string Status, string Fields, int Tier);

    private static readonly ListOrder<Row> Order = ListOrder<Row>.By(x => x.Tier).ThenBy(x => x.Id);

    // Explicit projections, including the row version from the same snapshot. No submitting account,
    // reviewer identity, workspace, unpublished source payload or remote markup crosses the boundary.
    private IQueryable<Row> Rows(string resource) => resource switch
    {
        "suggestions" => db.Database.SqlQueryRaw<Row>("""
            SELECT "Id"::text AS "Id", xmin::text AS "Revision", "Name", "Status",
                   jsonb_build_object('name', "Name", 'website', "Url", 'catalogId', "CatalogId",
                      'description', "Description", 'status', "Status", 'note', coalesce("Note", ''),
                      'item', coalesce("ItemId", ''), 'received', "CreatedAt")::text AS "Fields",
                   CASE WHEN "Status" = 'pending' THEN 0 ELSE 1 END AS "Tier"
            FROM "CatalogSuggestions"
            """),
        "catalog" => db.Database.SqlQueryRaw<Row>("""
            SELECT "Id", xmin::text AS "Revision", "Name", CASE WHEN "Hidden" THEN 'hidden' ELSE 'visible' END AS "Status",
                   jsonb_build_object('name', "Name", 'website', "Website", 'origin', "Origin",
                      'description', "Description", 'organization', coalesce("Organization", ''), 'license', coalesce("License", ''),
                      'visibility', CASE WHEN "Hidden" THEN 'Hidden' ELSE 'Visible' END)::text AS "Fields",
                   CASE WHEN "Hidden" THEN 0 ELSE 1 END AS "Tier"
            FROM "CatalogItems"
            """),
        "matches" => db.Database.SqlQueryRaw<Row>("""
            SELECT "Id"::text AS "Id", xmin::text AS "Revision", "Name", "Status",
                   jsonb_build_object('name', "Name", 'subject', "SubjectLabel", 'kind', "Kind",
                      'reason', "Reason", 'model', "Model", 'status', "Status")::text AS "Fields",
                   CASE WHEN "Status" = 'pending' THEN 0 ELSE 1 END AS "Tier"
            FROM "SubjectNameSuggestions" WHERE "Status" <> 'unknown'
            """),
        _ => throw Missing()
    };

    private static string[] Actions(string resource, string status) => (resource, status) switch
    {
        ("suggestions" or "matches", "pending") => ["approve", "reject"],
        ("matches", "approved") => ["reject"],
        ("matches", "rejected") => ["approve"],
        ("catalog", "visible") => ["hide"],
        ("catalog", "hidden") => ["restore"],
        _ => []
    };

    public async Task<ListPage<CurationItem>> ListAsync(CurationPage request, CancellationToken ct)
    {
        var rows = Rows(request.Resource);
        var q = request.Query?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(q))
            rows = rows.Where(r => r.Name.ToLower().Contains(q) || r.Id == q || r.Status == q);
        if (request.View is { } view)
        {
            var tier = view is "waiting" or "hidden" ? 0 : 1;
            rows = rows.Where(r => r.Tier == tier);
        }
        // Limit the complete JSON page even for long tool descriptions and URLs.
        var page = await Order.PageAsync(rows, request.Cursor, 10, ct);
        return page.Select(r => new CurationItem(r.Id, r.Revision,
            JsonSerializer.Deserialize<Dictionary<string, string>>(r.Fields)!, Actions(request.Resource, r.Status)));
    }

    private static RuleException Missing() => new(404, "Curation record unavailable.");
    private static RuleException Conflict() => new(409, "The curation record or request changed.");

    public Task<string> ApplyAsync(ApplyCuration request, Func<Task> edit, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({"biostox:curation:" + request.RequestId}, 0))", ct);
            var fingerprint = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
            var receipt = await db.CurationReceipts.FindAsync([request.RequestId], ct);
            if (receipt != null) return receipt.Fingerprint == fingerprint ? receipt.Revision : throw Conflict();

            await Lock(request.Resource, request.ItemId, ct);
            var row = await Rows(request.Resource).SingleOrDefaultAsync(r => r.Id == request.ItemId, ct) ?? throw Missing();
            if (request.Revision != row.Revision || !Actions(request.Resource, row.Status).Contains(request.Action))
                throw Conflict();

            await edit();
            var revision = await Rows(request.Resource).Where(r => r.Id == request.ItemId).Select(r => r.Revision).SingleAsync(ct);
            db.CurationReceipts.Add(new CurationReceipt(request.RequestId, fingerprint, revision));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return revision;
        });

    private async Task Lock(string resource, string id, CancellationToken ct)
    {
        if (resource == "catalog" && CatalogItemIds.IsValid(id))
        {
            await CatalogRows.LockAsync(db, ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT 1 FROM "CatalogItems" WHERE "Id" = {id} FOR UPDATE""", ct);
        }
        else if (resource == "suggestions" && Guid.TryParseExact(id, "D", out var suggestion))
        {
            await CatalogRows.LockAsync(db, ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT 1 FROM "CatalogSuggestions" WHERE "Id" = {suggestion} FOR UPDATE""", ct);
        }
        else if (resource == "matches" && Guid.TryParseExact(id, "D", out var match))
            await db.Database.ExecuteSqlInterpolatedAsync($"""SELECT 1 FROM "SubjectNameSuggestions" WHERE "Id" = {match} FOR UPDATE""", ct);
        else throw Missing();
    }
}
