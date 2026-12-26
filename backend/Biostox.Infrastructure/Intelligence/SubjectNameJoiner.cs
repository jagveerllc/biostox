using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Names;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Biostox.Infrastructure.Intelligence;

/// <summary>What a run of <see cref="SubjectNameJoiner"/> changed: known names, subjects that mean another one, records' links.</summary>
public sealed record SubjectJoinResult(int Names, int Subjects, int Links);

/// <summary>
/// Joins the subjects that are one drug or condition under several names. It builds the known names
/// (<see cref="SubjectNameBook"/>) from the curators' decisions, the bundled list and the stored approvals and studies,
/// decides what each stored subject means, and points the records' links and people's follows there. Every run starts from what is stored, so a
/// match that no longer holds comes apart again. Records keep the name they wrote (<see cref="DevelopmentSubject.NameId"/>).
/// </summary>
public sealed class SubjectNameJoiner(IntelligenceDbContext db)
{
    public async Task<SubjectJoinResult> RunAsync(CancellationToken cancellationToken)
    {
        var approvals = await ApprovalsAsync(cancellationToken);
        var studies = await StudiesAsync(cancellationToken);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await DevelopmentRows.LockAsync(db, cancellationToken);
            var reviewed = await db.SubjectNameSuggestions.AsNoTracking().Where(s => s.Status == SubjectNameSuggestionStatus.Approved)
                .OrderBy(s => s.ReviewedAt).ThenBy(s => s.Id).Select(s => new ReviewedName(s.Kind, s.Name, s.SubjectId, s.SubjectLabel)).ToListAsync(cancellationToken);
            var book = SubjectNameBook.Of(reviewed, SubjectNameList.Things, approvals, studies);
            var names = await SaveNamesAsync(book, cancellationToken);
            var subjects = await SaveMeaningsAsync(book, cancellationToken);
            var links = await db.Database.ExecuteSqlRawAsync(
                """
                UPDATE "DevelopmentSubjects" ds SET "SubjectId" = coalesce(s."SameAsId", s."Id")
                FROM "Subjects" s WHERE s."Id" = ds."NameId" AND ds."SubjectId" <> coalesce(s."SameAsId", s."Id")
                """, cancellationToken);
            await MoveFollowsAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SubjectJoinResult(names, subjects, links);
        });
    }

    /// <summary>
    /// Whoever follows a name that means another subject by now follows that one. Of a list's follows of the same subject
    /// the first stays.
    /// </summary>
    private async Task MoveFollowsAsync(CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            DELETE FROM "Follows" WHERE "Id" IN (
                SELECT m."Id" FROM (
                    SELECT f."Id", row_number() OVER (
                        PARTITION BY f."WorkspaceId", f."UserId", coalesce(s."SameAsId", s."Id") ORDER BY f."CreatedAt", f."Id") AS n
                    FROM "Follows" f JOIN "Subjects" s ON s."Id" = f."TargetId" WHERE f."TargetKind" = @kind) m
                WHERE m.n > 1)
            """, [new NpgsqlParameter("kind", FollowKind.Subject)], ct);
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE "Follows" f SET "TargetId" = m."Id", "Label" = left(m."Label", @length)
            FROM "Subjects" s JOIN "Subjects" m ON m."Id" = coalesce(s."SameAsId", s."Id")
            WHERE f."TargetKind" = @kind AND s."Id" = f."TargetId" AND (f."TargetId" <> m."Id" OR f."Label" <> left(m."Label", @length))
            """, [new NpgsqlParameter("kind", FollowKind.Subject), new NpgsqlParameter("length", Follow.MaxLabelLength)], ct);
    }

    /// <summary>Stores the subjects that names mean, under the label they are listed with, and the names.</summary>
    private async Task<int> SaveNamesAsync(SubjectNameBook book, CancellationToken ct)
    {
        await DevelopmentRows.InsertSubjectsAsync(db, book.Subjects.Select(s => (s.Key, s.Value.Kind, s.Value.Label, (string?)null)).ToList(), ct);
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE "Subjects" s SET "Label" = b.label FROM unnest(@ids, @labels) AS b(id, label) WHERE s."Id" = b.id AND s."Label" <> b.label
            """, [DevelopmentRows.Text("ids", book.Subjects.Keys), DevelopmentRows.Text("labels", book.Subjects.Values.Select(s => s.Label))], ct);
        var names = book.Names;
        NpgsqlParameter[] all() =>
        [
            DevelopmentRows.Text("kinds", names.Select(n => n.Kind.ToString())), DevelopmentRows.Text("keys", names.Select(n => n.Key)),
            DevelopmentRows.Text("subjects", names.Select(n => n.SubjectId)), DevelopmentRows.Text("labels", names.Select(n => n.Label)),
            DevelopmentRows.Text("bases", names.Select(n => n.Basis))
        ];
        var removed = await db.Database.ExecuteSqlRawAsync(
            """
            DELETE FROM "SubjectNames" n WHERE NOT EXISTS (SELECT 1 FROM unnest(@kinds, @keys) AS b(kind, key) WHERE b.kind = n."Kind" AND b.key = n."Key")
            """, all()[..2], ct);
        return removed + await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "SubjectNames" ("Kind", "Key", "SubjectId", "Label", "Basis")
            SELECT * FROM unnest(@kinds, @keys, @subjects, @labels, @bases)
            ON CONFLICT ("Kind", "Key") DO UPDATE SET "SubjectId" = EXCLUDED."SubjectId", "Label" = EXCLUDED."Label", "Basis" = EXCLUDED."Basis"
            WHERE ("SubjectNames"."SubjectId", "SubjectNames"."Label", "SubjectNames"."Basis") IS DISTINCT FROM (EXCLUDED."SubjectId", EXCLUDED."Label", EXCLUDED."Basis")
            """, all(), ct);
    }

    /// <summary>Decides what each stored drug, product and condition means. Returns how many changed.</summary>
    private async Task<int> SaveMeaningsAsync(SubjectNameBook book, CancellationToken ct)
    {
        var stored = await db.Database.SqlQueryRaw<SubjectRow>(
            """
            SELECT s."Id", s."Kind", s."Label", s."SameAsId", (SELECT count(*)::int FROM "DevelopmentSubjects" ds WHERE ds."NameId" = s."Id") AS "Records"
            FROM "Subjects" s WHERE s."Kind" IN ('Condition', 'Intervention', 'Product')
            """).ToListAsync(ct);
        var meanings = new Dictionary<string, string>(StringComparer.Ordinal);
        var unknown = new Dictionary<(SubjectKind, string), List<SubjectRow>>();
        foreach (var subject in stored)
        {
            var group = SubjectNameParser.GroupOf(subject.SubjectKind)!.Value;
            if (book.Subjects.ContainsKey(subject.Id))
                continue;
            if (book.Resolve(group, subject.Label) is { } root)
                meanings[subject.Id] = root;
            else if (SubjectNameKey.Of(SubjectNameParser.Plain(group, subject.Label)) is { Length: > 0 } key)
                (unknown.TryGetValue((group, key), out var same) ? same : unknown[(group, key)] = []).Add(subject);
        }
        // Spellings of a name that nothing explains, under the plain one: "CMS-D001 50 mg" and "CMS-D001 100 mg" are CMS-D001.
        var plain = new List<(string Id, SubjectKind Kind, string Label, string? SameAsId)>();
        foreach (var ((group, _), spellings) in unknown.Where(s => s.Value.Count > 1))
        {
            var label = SubjectNameParser.Plain(group, spellings.OrderByDescending(s => s.Records).ThenBy(s => s.Id, StringComparer.Ordinal).First().Label);
            var root = SubjectKey.Id(group, label);
            plain.Add((root, group, label, null));
            foreach (var other in spellings.Where(s => s.Id != root))
                meanings[other.Id] = root;
        }
        await DevelopmentRows.InsertSubjectsAsync(db, plain, ct);
        var changed = stored.Where(s => s.SameAsId != meanings.GetValueOrDefault(s.Id)).ToList();
        if (changed.Count > 0)
            await db.Database.ExecuteSqlRawAsync(
                """UPDATE "Subjects" s SET "SameAsId" = b.means FROM unnest(@ids, @means) AS b(id, means) WHERE s."Id" = b.id""",
                [DevelopmentRows.Text("ids", changed.Select(s => s.Id)), DevelopmentRows.Text("means", changed.Select(s => meanings.GetValueOrDefault(s.Id)))], ct);
        return changed.Count;
    }

    private async Task<List<ApprovalNames>> ApprovalsAsync(CancellationToken ct) =>
        (await db.Developments.AsNoTracking().Where(d => d.Kind == DevelopmentKind.Approval).OrderBy(d => d.Id).Select(d => d.Facts).ToListAsync(ct))
        .Select(json =>
        {
            using var facts = JsonDocument.Parse(json);
            return new ApprovalNames(Strings(facts.RootElement, DevelopmentFacts.Products), Strings(facts.RootElement, DevelopmentFacts.ActiveIngredients));
        }).ToList();

    private async Task<List<StudyNames>> StudiesAsync(CancellationToken ct)
    {
        var rows = await db.Database.SqlQueryRaw<StudyRow>(
            """
            SELECT d."Id", (d."Facts" -> @fact)::text AS "Names" FROM "Developments" d
            WHERE d."Kind" = 'ClinicalStudy' AND jsonb_typeof(d."Facts" -> @fact) = 'object'
            """, new NpgsqlParameter("fact", NpgsqlDbType.Text) { Value = DevelopmentFacts.OtherNames }).ToListAsync(ct);
        return rows.SelectMany(row =>
        {
            using var names = JsonDocument.Parse(row.Names);
            return names.RootElement.EnumerateObject().Select(n => new StudyNames(row.Id, n.Name, Strings(names.RootElement, n.Name))).ToList();
        }).ToList();
    }

    private static List<string> Strings(JsonElement facts, string name) =>
        facts.TryGetProperty(name, out var values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).ToList()
            : [];

    private sealed record SubjectRow(string Id, string Kind, string Label, string? SameAsId, int Records)
    {
        public SubjectKind SubjectKind => Enum.Parse<SubjectKind>(Kind);
    }

    private sealed record StudyRow(string Id, string Names);
}
