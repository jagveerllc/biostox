using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Biostox.Application.Common;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Names;
using Biostox.Application.Explore.Store;
using Biostox.Domain;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Biostox.Infrastructure.Intelligence;

/// <summary>
/// What the writer and the seed import share: bounding a draft to the store's limits, turning it into rows, and
/// the cross-process write lock. Their conflict rules differ (the writer updates, the import only inserts).
/// </summary>
internal static partial class DevelopmentRows
{
    public const int MaxSubjects = 200;
    public const int MaxPlaces = 1000;
    public const int MaxAssociations = 60;

    /// <summary>
    /// Organization relations whose names are matched to issuers: a study's lead sponsor and collaborators, an award's
    /// awardee, an approval's sponsor (Drugs@FDA) or applicant (device PMAs), and the bundled collection's spellings of
    /// the same roles. Organizations a record only mentions ("Named in announcement") or an author's institution aren't.
    /// </summary>
    public static readonly HashSet<string> IssuerRelations =
    [
        "Lead sponsor", "Collaborator", "Awardee", "Sponsor", "Applicant",
        "Award recipient", "Regulatory applicant location", "Consultation applicant location", "Developer"
    ];

    // Any constant works as long as every writer uses it ("BioDevs" in ASCII).
    private const long WriteLockKey = 0x42696F44657673;

    /// <summary>
    /// The draft cleaned (<see cref="UntrustedText"/>: no NUL or other control characters, no lone surrogates, in
    /// any text or fact) and cut to the column limits, with unusable subjects, places and associations dropped, or
    /// null when the draft itself can't be stored (bad id or source key, no title, a URL that isn't absolute http(s)).
    /// </summary>
    public static ClassifiedDraft? Normalize(ClassifiedDraft classified) => Normalize(classified, out _);

    /// <summary>The draft cleaned and cut to the store's limits, or null with the <paramref name="reason"/> it is refused.</summary>
    public static ClassifiedDraft? Normalize(ClassifiedDraft classified, out string? reason)
    {
        reason = null;
        if (classified.Draft is null)
        {
            reason = "no draft";
            return null;
        }
        var d = Clean(classified.Draft);
        reason = d.Id is null || !IdPattern().IsMatch(d.Id) ? "the id isn't a development id"
            : d.SourceKey is null || !IsSourceKey(d.SourceKey) ? $"unknown source key '{StoredText.Cut(d.SourceKey ?? "", 60)}'"
            : string.IsNullOrWhiteSpace(d.Title) ? "no title"
            : string.IsNullOrWhiteSpace(d.NativeId) || d.NativeId.Length > Development.MaxNativeIdLength ? "no native id, or one too long"
            : d.Url is null || d.Url.Length > Development.MaxUrlLength || !Uri.TryCreate(d.Url, UriKind.Absolute, out var url)
              || url.Scheme is not ("https" or "http") ? "the URL isn't an http(s) URL within the length limit"
            : !Enum.IsDefined(d.Kind) ? "unknown kind"
            : d.Evidence is null ? "no evidence"
            : d.Facts is null ? "no facts"
            : null;
        if (reason is not null || d.Evidence is null)
        {
            reason = $"{StoredText.Cut(d.Id ?? "(no id)", 80)}: {reason ?? "no evidence"}";
            return null;
        }

        var draft = d with
        {
            Title = StoredText.Cut(d.Title.Trim(), Development.MaxTitleLength),
            Summary = StoredText.Cut(d.Summary ?? "", Development.MaxSummaryLength),
            Publisher = StoredText.Cut(d.Publisher ?? "", Development.MaxPublisherLength),
            Evidence = new DraftEvidence(StoredText.Cut(d.Evidence.Text ?? "", Development.MaxEvidenceTextLength),
                StoredText.Cut(d.Evidence.Kind ?? "", Development.MaxEvidenceKindLength), StoredText.Cut(d.Evidence.Locator ?? "", Development.MaxEvidenceLocatorLength)),
            License = StoredText.Cut(d.License ?? "", Development.MaxLicenseLength),
            Subjects = (d.Subjects ?? [])
                .Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Label) && !string.IsNullOrWhiteSpace(s.Relation) && Enum.IsDefined(s.Kind))
                .Select(s => s with { Label = StoredText.Cut(s.Label.Trim(), Subject.MaxLabelLength), Relation = StoredText.Cut(s.Relation.Trim(), DevelopmentSubject.MaxRelationLength) })
                .DistinctBy(s => (SubjectKey.Id(s.Kind, s.Label), s.Relation))
                .Take(MaxSubjects).ToList(),
            Places = (d.Places ?? [])
                .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Label) && DevelopmentPlace.IsPrecision(p.Precision)
                    && double.IsFinite(p.Latitude) && p.Latitude is >= -90 and <= 90 && double.IsFinite(p.Longitude) && p.Longitude is >= -180 and <= 180)
                .Select(p => p with
                {
                    Label = StoredText.Cut(p.Label, DevelopmentPlace.MaxLabelLength), Role = StoredText.Cut(p.Role ?? "", DevelopmentPlace.MaxRoleLength),
                    Context = StoredText.Cut(p.Context ?? "", DevelopmentPlace.MaxContextLength), Locator = StoredText.Cut(p.Locator ?? "", DevelopmentPlace.MaxLocatorLength)
                })
                .Take(MaxPlaces).ToList()
        };
        var classification = classified.Classification ?? DevelopmentClassification.None;
        return new ClassifiedDraft(draft, new DevelopmentClassification(
            (classification.Domains ?? []).Where(x => x is not null && ExploreTaxonomy.IsDomain(x)).Distinct().ToList(),
            Associations(classification.Associations)) { Study = classification.Study });
    }

    public static IReadOnlyList<DraftAssociation> Associations(IEnumerable<DraftAssociation>? associations) =>
        (associations ?? [])
            .Where(a => a is not null && a.StructureId is not null && ExploreTaxonomy.IsStructure(a.StructureId))
            .Select(a => a with
            {
                Role = StoredText.Cut(Text(a.Role) ?? "", DevelopmentStructure.MaxRoleLength),
                Context = StoredText.Cut(Text(a.Context) ?? "", DevelopmentStructure.MaxContextLength),
                Explanation = StoredText.Cut(Text(a.Explanation) ?? "", DevelopmentStructure.MaxExplanationLength),
                Locator = StoredText.Cut(Text(a.Locator) ?? "", DevelopmentStructure.MaxLocatorLength),
                MatchedText = a.MatchedText is null ? null : StoredText.Cut(UntrustedText.Clean(a.MatchedText), DevelopmentStructure.MaxMatchedTextLength)
            })
            .DistinctBy(a => a.StructureId)
            .Take(MaxAssociations).ToList();

    public static DevelopmentContent Content(DevelopmentDraft d, string hash) => new(
        d.Id, d.Kind, d.Title, d.Summary, d.Url, d.Publisher, d.SourceKey, d.NativeId, d.EventDate,
        d.Facts.ToJsonString(), d.Evidence.Text, d.Evidence.Kind, d.Evidence.Locator, d.License, hash);

    public static IEnumerable<DevelopmentStructure> Structures(string basis, IEnumerable<DraftAssociation> associations) =>
        associations.Select(a => new DevelopmentStructure(a.StructureId, basis, a.Role, a.Context, a.Explanation, a.Locator, a.MatchedText));

    /// <summary>
    /// Applies the draft's subjects and places to <paramref name="development"/>; <paramref name="meanings"/> comes from
    /// <see cref="EnsureSubjectsAsync"/>.
    /// </summary>
    public static void ApplySources(Development development, DevelopmentDraft d, IReadOnlyDictionary<string, string> meanings)
    {
        development.ReplaceSubjects(d.Subjects.Select(s =>
        {
            var id = SubjectKey.Id(s.Kind, s.Label);
            return new DevelopmentSubject(id, meanings[id], s.Relation);
        }));
        development.ReplacePlaces(d.Places.Select(p => new DevelopmentPlace(p.Label, p.Latitude, p.Longitude, p.Role, p.Context, p.Locator, p.Precision, p.Recruiting)));
    }

    /// <summary>
    /// Indexes what a search finds a record by besides its title and summary: its subjects' labels, the linked issuers'
    /// symbols and names, and what a drug's label says it is for.
    /// </summary>
    public static void Index(Development development, IEnumerable<string> labels, IReadOnlyDictionary<string, string> issuerNames)
    {
        using var facts = JsonDocument.Parse(development.Facts);
        development.IndexSubjects(labels.Concat(development.Companies)
            .Concat(development.Companies.Select(c => issuerNames.GetValueOrDefault(c, "")))
            .Concat(facts.RootElement.Texts(DevelopmentFacts.Indications)));
    }

    /// <summary>
    /// Inserts the subjects the drafts name that aren't stored yet (the first label seen is kept), and returns what each
    /// subject means: itself, or the one it is another name of.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, string>> EnsureSubjectsAsync(IntelligenceDbContext db, IEnumerable<DevelopmentDraft> drafts,
        CancellationToken ct)
    {
        var subjects = drafts.SelectMany(d => d.Subjects).Select(s => (Id: SubjectKey.Id(s.Kind, s.Label), s.Kind, s.Label)).DistinctBy(s => s.Id).ToList();
        var ids = subjects.Select(s => s.Id).ToArray();
        var meanings = await db.Subjects.AsNoTracking().Where(s => ids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.SameAsId ?? s.Id, StringComparer.Ordinal, ct);
        var added = subjects.Where(s => !meanings.ContainsKey(s.Id)).ToList();
        if (added.Count == 0)
            return meanings;

        var keys = added.Where(s => SubjectNameParser.GroupOf(s.Kind) is not null)
            .SelectMany(s => SubjectNameParser.Keys(SubjectNameParser.GroupOf(s.Kind)!.Value, s.Label)).Distinct().ToArray();
        var names = (await db.SubjectNames.AsNoTracking().Where(n => keys.Contains(n.Key)).ToListAsync(ct)).ToDictionary(n => (n.Kind, n.Key), n => n.SubjectId);
        foreach (var (id, kind, label) in added)
            meanings[id] = SubjectNameParser.GroupOf(kind) is { } group && SubjectNameParser.Resolve(group, label, key => names.GetValueOrDefault((group, key))) is { } root ? root : id;
        await InsertSubjectsAsync(db, added.Select(s => (s.Id, s.Kind, s.Label, SameAsId: meanings[s.Id] == s.Id ? null : meanings[s.Id])).ToList(), ct);
        return meanings;
    }

    /// <summary>Inserts the subjects that aren't stored yet.</summary>
    public static Task InsertSubjectsAsync(IntelligenceDbContext db, IReadOnlyCollection<(string Id, SubjectKind Kind, string Label, string? SameAsId)> subjects,
        CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "Subjects" ("Id", "Kind", "Label", "NormalizedLabel", "SameAsId")
            SELECT * FROM unnest(@ids, @kinds, @labels, @normalized, @means)
            ON CONFLICT ("Id") DO NOTHING
            """,
            [
                Text("ids", subjects.Select(s => s.Id)), Text("kinds", subjects.Select(s => s.Kind.ToString())), Text("labels", subjects.Select(s => s.Label)),
                Text("normalized", subjects.Select(s => StoredText.Cut(SubjectKey.Normalize(s.Label), Subject.MaxLabelLength))),
                Text("means", subjects.Select(s => s.SameAsId))
            ], ct);

    /// <summary>
    /// Recomputes <c>PlaceCells</c> for <paramref name="cells"/> from the stored places (call it after saving):
    /// the most common label, the mean position and the count; a cell left without places is removed.
    /// </summary>
    public static async Task RefreshCellsAsync(IntelligenceDbContext db, IEnumerable<string> cells, CancellationToken ct)
    {
        var keys = cells.Distinct(StringComparer.Ordinal).ToArray();
        if (keys.Length == 0)
            return;
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "PlaceCells" ("CellKey", "Label", "Latitude", "Longitude", "Places")
            SELECT p."CellKey", mode() WITHIN GROUP (ORDER BY p."Label"), avg(p."Latitude"), avg(p."Longitude"), count(*)::int
            FROM unnest(@cells) AS c("Key") JOIN "DevelopmentPlaces" p ON p."CellKey" = c."Key"
            GROUP BY p."CellKey"
            ON CONFLICT ("CellKey") DO UPDATE SET "Label" = EXCLUDED."Label", "Latitude" = EXCLUDED."Latitude",
                "Longitude" = EXCLUDED."Longitude", "Places" = EXCLUDED."Places"
            """, [Text("cells", keys)], ct);
        await db.Database.ExecuteSqlRawAsync(
            """
            DELETE FROM "PlaceCells" pc USING unnest(@cells) AS c("Key")
            WHERE pc."CellKey" = c."Key" AND NOT EXISTS (SELECT 1 FROM "DevelopmentPlaces" p WHERE p."CellKey" = pc."CellKey")
            """, [Text("cells", keys)], ct);
    }

    /// <summary>Serializes development writes across processes until the current transaction ends.</summary>
    public static Task LockAsync(IntelligenceDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock({0})", [WriteLockKey], ct);

    /// <summary>Every text of the draft, its facts included, made storable; clean values stay the same strings.</summary>
    private static DevelopmentDraft Clean(DevelopmentDraft d) => d with
    {
        Id = Text(d.Id)!, Title = Text(d.Title)!, Summary = Text(d.Summary)!, Url = Text(d.Url)!, Publisher = Text(d.Publisher)!,
        SourceKey = Text(d.SourceKey)!, NativeId = Text(d.NativeId)!, License = Text(d.License)!,
        Facts = d.Facts is null || IsClean(d.Facts) ? d.Facts! : (JsonObject)CleanCopy(d.Facts)!,
        Evidence = d.Evidence is null ? null! : new DraftEvidence(Text(d.Evidence.Text)!, Text(d.Evidence.Kind)!, Text(d.Evidence.Locator)!),
        Subjects = d.Subjects?.Select(s => s is null ? s! : s with { Label = Text(s.Label)!, Relation = Text(s.Relation)! }).ToList()!,
        Places = d.Places?.Select(p => p is null ? p! : p with
        {
            Label = Text(p.Label)!, Role = Text(p.Role)!, Context = Text(p.Context)!, Locator = Text(p.Locator)!, Precision = Text(p.Precision)!
        }).ToList()!
    };

    private static string? Text(string? text) => text is null ? null : UntrustedText.Clean(text);

    private static bool IsClean(JsonNode? node) => node switch
    {
        JsonObject o => o.All(p => UntrustedText.IsClean(p.Key) && IsClean(p.Value)),
        JsonArray a => a.All(IsClean),
        JsonValue v => !v.TryGetValue<string>(out var text) || UntrustedText.IsClean(text),
        _ => true
    };

    private static JsonNode? CleanCopy(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                var copy = new JsonObject();
                foreach (var (key, value) in o)
                    copy[UntrustedText.Clean(key)] = CleanCopy(value);
                return copy;
            case JsonArray a:
                return new JsonArray(a.Select(CleanCopy).ToArray());
            case JsonValue v when v.TryGetValue<string>(out var text):
                return JsonValue.Create(UntrustedText.Clean(text));
            default:
                return node?.DeepClone();
        }
    }

    /// <summary>A text[] parameter.</summary>
    public static NpgsqlParameter Text(string name, IEnumerable<string?> values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values.ToArray() };

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,159}$")]
    private static partial Regex IdPattern();

    /// <summary>A source key the store accepts: one of <see cref="ExploreSources.DevelopmentKeys"/>, or a feed's.</summary>
    public static bool IsSourceKey(string key) => ExploreSources.DevelopmentKeys.Contains(key) || FeedKeyPattern().IsMatch(key);

    [GeneratedRegex("^feed:[a-z0-9][a-z0-9-]{0,54}$")]
    private static partial Regex FeedKeyPattern();
}
