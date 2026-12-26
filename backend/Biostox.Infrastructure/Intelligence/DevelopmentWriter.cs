using System.Globalization;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Domain;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Biostox.Infrastructure.Intelligence;

/// <summary>
/// The store's write side on the scoped <see cref="IntelligenceDbContext"/>. Inside the caller's
/// transaction it writes there; otherwise it opens its own (with the context's retry strategy, clearing the change
/// tracker on each attempt). Either way it takes the cross-process write lock first.
/// </summary>
public sealed class DevelopmentWriter(IntelligenceDbContext db, IIssuerDirectory issuers, TimeProvider clock) : IDevelopmentWriter
{
    public Task<DevelopmentWriteResult> UpsertAsync(IReadOnlyList<ClassifiedDraft> drafts, CancellationToken cancellationToken = default) =>
        InTransactionAsync(() => UpsertCoreAsync(drafts, cancellationToken), cancellationToken);

    public Task<int> ReclassifyAsync(IReadOnlyList<DevelopmentReclassification> reclassifications, CancellationToken cancellationToken = default) =>
        InTransactionAsync(() => ReclassifyCoreAsync(reclassifications, cancellationToken), cancellationToken);

    public Task<PublicationWriteResult> UpsertPublicationsAsync(PublicationBatch batch, CancellationToken cancellationToken = default) =>
        batch.Publications.Count == 0 && batch.Alerts.Count == 0
            ? Task.FromResult(PublicationWriteResult.None)
            : InTransactionAsync(() => UpsertPublicationsCoreAsync(batch, cancellationToken), cancellationToken);

    private async Task<DevelopmentWriteResult> UpsertCoreAsync(IReadOnlyList<ClassifiedDraft> drafts, CancellationToken ct)
    {
        string? firstRejection = null;
        var valid = drafts.Select(d =>
        {
            var normalized = DevelopmentRows.Normalize(d, out var reason);
            firstRejection ??= reason;
            return normalized;
        }).ToList();
        var rejected = valid.Count(v => v is null);
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        // Overlapping pages can contain multiple revisions of the same id, in either order.
        // For ties, keep the last draft so metadata corrections to an existing revision still apply.
        var batch = valid.OfType<ClassifiedDraft>().GroupBy(v => v.Draft.Id)
            .Select(g => g.Aggregate((a, b) => a.Draft.SourceKey == b.Draft.SourceKey
                && Revision(a.Draft.SourceKey, a.Draft.Facts, today) > Revision(b.Draft.SourceKey, b.Draft.Facts, today) ? a : b))
            .ToList();
        if (batch.Count == 0)
            return new(0, 0, 0, 0, rejected, firstRejection);

        var ids = batch.Select(b => b.Draft.Id).ToList();
        var existing = await db.Developments
            .Include(d => d.Structures).Include(d => d.Subjects).Include(d => d.Places).Include(d => d.Issuers)
            .AsSplitQuery()
            .Where(d => ids.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, ct);
        var matches = await issuers.MatchAsync(batch.SelectMany(b => IssuerLabels(b.Draft)).Distinct().ToList(), ct);
        var byLabel = matches.ToLookup(m => SubjectKey.Normalize(m.MatchedLabel));
        var issuerNames = await db.Issuers.AsNoTracking().ToDictionaryAsync(i => i.Symbol, i => i.Name, ct);
        var filers = await FilersAsync(batch.Select(b => FilerCik(b.Draft)).OfType<string>().Distinct().ToList(), ct);

        var meanings = await DevelopmentRows.EnsureSubjectsAsync(db, batch.Select(b => b.Draft), ct);
        var now = clock.GetUtcNow().ToUniversalTime();
        // New developments' first-seen time and changes' detection time: one stamp, taken lazily under the lock.
        DateTimeOffset? stamp = null;
        async Task<DateTimeOffset> StampAsync() => stamp ??= await NextStampAsync(now, ct);
        var cells = new HashSet<string>(StringComparer.Ordinal);
        int inserted = 0, updated = 0, unchanged = 0, skipped = 0, changed = 0;
        foreach (var (draft, classification) in batch)
        {
            var hash = draft.ContentHash();
            if (!existing.TryGetValue(draft.Id, out var development))
            {
                development = Development.Create(DevelopmentRows.Content(draft, hash), await StampAsync(), draft.IsBackfill);
                Apply(development, draft, classification, meanings, byLabel, issuerNames, filers);
                db.Developments.Add(development);
                cells.UnionWith(development.CellKeys);
                inserted++;
            }
            else if (development.SourceKey != draft.SourceKey ||
                     (development.ContentHash != hash && OlderRevision(development, draft, today)))
            {
                skipped++;
            }
            else if (development.ContentHash != hash)
            {
                cells.UnionWith(development.CellKeys);
                var changes = TrackedFacts.Diff(development.Kind, development.Facts, draft.Facts);
                if (changes.Count > 0 && development.Kind == draft.Kind)
                {
                    var detectedAt = await StampAsync();
                    db.DevelopmentChanges.AddRange(changes.Select(c => DevelopmentChange.Create(development.Id, c.Field, c.Before, c.After, detectedAt)));
                    changed += changes.Count;
                }
                development.Update(DevelopmentRows.Content(draft, hash), now);
                Apply(development, draft, classification, meanings, byLabel, issuerNames, filers);
                cells.UnionWith(development.CellKeys);
                updated++;
            }
            else if (development.ClassificationRevision != ExploreTaxonomy.ClassificationRevision)
            {
                Classify(development, classification, ExploreTaxonomy.ClassificationRevision);
                if (!FilerLinked(development, draft, filers))
                {
                    LinkFiler(development, draft, filers);
                    DevelopmentRows.Index(development, draft.Subjects.Select(s => s.Label), issuerNames);
                }
                updated++;
            }
            else if (!FilerLinked(development, draft, filers))
            {
                // A company that took the filer's CIK after the filing was stored (the issuer list grew): link it now.
                LinkFiler(development, draft, filers);
                DevelopmentRows.Index(development, draft.Subjects.Select(s => s.Label), issuerNames);
                updated++;
            }
            else
            {
                unchanged++;
            }
        }
        await db.SaveChangesAsync(ct);
        await DevelopmentRows.RefreshCellsAsync(db, cells, ct);
        return new(inserted, updated, unchanged, skipped, rejected, firstRejection) { Changes = changed };
    }

    // A lagging registry mirror or a replay of an older preprint version must not undo a newer record.
    private static bool OlderRevision(Development stored, DevelopmentDraft incoming, DateOnly today) =>
        stored.SourceKey is ExploreSources.ClinicalTrials or ExploreSources.BioRxivKey or ExploreSources.MedRxivKey
        && Revision(stored.SourceKey, JsonNode.Parse(stored.Facts), today) > Revision(incoming.SourceKey, incoming.Facts, today);

    private static int Revision(string source, JsonNode? facts, DateOnly today) => source switch
    {
        ExploreSources.ClinicalTrials when SourceJson.Date(facts?[DevelopmentFacts.LastUpdatedDate]?.ToString()) is { } date
            && date <= today.AddDays(SourceJson.MaxDaysAhead) => date.DayNumber,
        ExploreSources.BioRxivKey or ExploreSources.MedRxivKey when int.TryParse(facts?[DevelopmentFacts.Version]?.ToString(),
            NumberStyles.None, CultureInfo.InvariantCulture, out var version) => version,
        _ => -1
    };

    private async Task<int> ApplyAlertsAsync(IReadOnlyList<PublicationAlert> alerts, CancellationToken ct)
    {
        if (alerts.Count == 0) return 0;
        var pmids = alerts.Select(a => a.Pmid).Distinct().ToList();
        var previous = await db.PublicationNotices.AsNoTracking().Where(a => pmids.Contains(a.Pmid))
            .Select(a => new PublicationAlert(a.Pmid, a.Warning)).ToListAsync(ct);
        var added = alerts.Except(previous).ToList();
        if (added.Count == 0) return 0;
        // Include previously flagged articles when an expression of concern becomes a retraction.
        var affected = await db.StudyPublications.IgnoreQueryFilters().AsNoTracking()
            .Where(p => pmids.Contains(p.Pmid)).Select(p => new { p.DevelopmentId, p.Pmid }).ToListAsync(ct);
        var byPmid = affected.ToLookup(p => p.Pmid);
        var stamp = await NextStampAsync(clock.GetUtcNow().ToUniversalTime(), ct);
        var changes = 0;
        foreach (var alert in added)
        {
            db.PublicationNotices.Add(new PublicationNotice(alert.Pmid, alert.Warning, stamp));
            var reason = alert.Warning == PublicationWarning.Retraction ? "Retraction" : "Expression of concern";
            foreach (var citation in byPmid[alert.Pmid])
            {
                db.DevelopmentChanges.Add(DevelopmentChange.Create(citation.DevelopmentId,
                    DevelopmentFacts.PublicationNotice, null, $"{reason} (PMID {alert.Pmid})", stamp));
                changes++;
            }
        }
        await db.SaveChangesAsync(ct);
        return changes;
    }

    private async Task<PublicationWriteResult> UpsertPublicationsCoreAsync(PublicationBatch batch, CancellationToken ct)
    {
        var changes = await ApplyAlertsAsync(batch.Alerts, ct);
        var normalized = batch.Publications.Select(StudyPublicationRows.Normalize).ToList();
        var rejected = normalized.Count(p => p is null);
        var valid = normalized.OfType<StudyPublicationDraft>().GroupBy(p => (p.DevelopmentId, p.Pmid)).Select(g => g.Last()).ToList();
        var ids = valid.Select(p => p.DevelopmentId).Distinct().ToList();
        var studies = await db.Developments.AsNoTracking()
            .Where(d => ids.Contains(d.Id) && d.Kind == DevelopmentKind.ClinicalStudy)
            .ToDictionaryAsync(d => d.Id, d => d.FirstSeenAt, ct);
        rejected += valid.Count(p => !studies.ContainsKey(p.DevelopmentId));
        valid = valid.Where(p => studies.ContainsKey(p.DevelopmentId)).ToList();
        if (valid.Count == 0)
            return new(0, 0, changes, rejected);

        var pmids = valid.Select(p => p.Pmid).Distinct().ToList();
        // Absence of a warning in a later payload does not rescind an explicit notice.
        var blocked = (await db.PublicationNotices.AsNoTracking().Where(n => pmids.Contains(n.Pmid))
            .Select(n => n.Pmid).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        valid.RemoveAll(p => blocked.Contains(p.Pmid));
        var stored = await db.StudyPublications
            .Where(p => ids.Contains(p.DevelopmentId) && pmids.Contains(p.Pmid))
            .ToDictionaryAsync(p => (p.DevelopmentId, p.Pmid), ct);
        var now = clock.GetUtcNow().ToUniversalTime();
        DateTimeOffset? stamp = null;
        int inserted = 0, updated = 0;
        foreach (var p in valid)
        {
            if (stored.TryGetValue((p.DevelopmentId, p.Pmid), out var row))
            {
                if (row.Update(p.Title, p.Journal, p.PublishedOn, p.Doi))
                    updated++;
                continue;
            }
            // Stamped like new developments and their changes, so New's marker never passes a page still being written.
            stamp ??= await NextStampAsync(now, ct);
            db.StudyPublications.Add(StudyPublication.Create(p.DevelopmentId, p.Pmid, p.Title, p.Journal, p.PublishedOn, p.Doi, stamp.Value));
            inserted++;
            // News only for a study the previous complete sweep already asked about: it had no such article then.
            if (batch.ChangesFrom is { } from && studies[p.DevelopmentId] < from && !batch.Backfill.Contains(p.DevelopmentId))
            {
                db.DevelopmentChanges.Add(DevelopmentChange.Create(p.DevelopmentId, DevelopmentFacts.ResultsPublished, null,
                    StudyPublicationRows.Describe(p), stamp.Value));
                changes++;
            }
        }
        await db.SaveChangesAsync(ct);
        return new(inserted, updated, changes, rejected);
    }

    private async Task<int> ReclassifyCoreAsync(IReadOnlyList<DevelopmentReclassification> reclassifications, CancellationToken ct)
    {
        var byId = reclassifications.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.Last());
        var ids = byId.Keys.ToList();
        var developments = await db.Developments.Include(d => d.Structures).Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        var changed = 0;
        foreach (var development in developments)
        {
            // Computed from a read taken before this lock: another writer may have stored newer content since.
            var r = byId[development.Id];
            if (development.ClassificationRevision >= r.Revision || (r.ContentHash is not null && r.ContentHash != development.ContentHash))
                continue;
            Classify(development, r.Classification, r.Revision);
            changed++;
        }
        await db.SaveChangesAsync(ct);
        return changed;
    }

    /// <summary>
    /// When this batch's new developments (or PubMed articles) are first seen and its changes detected: now, or just
    /// after the latest stored first-seen or detection time if that is later (another worker's clock ran ahead, or an
    /// earlier batch had the same now). Taken under the write lock, so it is later than every committed batch's and
    /// earlier than every later one's: New's marker never passes a batch still being written, and a source's backfill
    /// stamp (the newest stored one) never counts a later batch as part of it.
    /// </summary>
    private async Task<DateTimeOffset> NextStampAsync(DateTimeOffset now, CancellationToken ct)
    {
        var stamps = await db.Database.SqlQueryRaw<DateTimeOffset>(
            """
            SELECT GREATEST(@now,
                (SELECT max("FirstSeenAt") FROM "Developments") + interval '1 microsecond',
                (SELECT max("FirstSeenAt") FROM "StudyPublications") + interval '1 microsecond',
                (SELECT max("DetectedAt") FROM "DevelopmentChanges") + interval '1 microsecond') AS "Value"
            """,
            new NpgsqlParameter("now", now)).ToListAsync(ct);
        return stamps.Single();
    }

    private static void Apply(Development development, DevelopmentDraft draft, DevelopmentClassification classification,
        IReadOnlyDictionary<string, string> meanings, ILookup<string, IssuerMatch> byLabel, IReadOnlyDictionary<string, string> issuerNames,
        ILookup<string, string> filers)
    {
        DevelopmentRows.ApplySources(development, draft, meanings);
        Classify(development, classification, ExploreTaxonomy.ClassificationRevision);
        LinkFiler(development, draft, filers);
        development.ReplaceIssuers(IssuerBasis.Alias, draft.Subjects
            .Where(s => s.Kind == SubjectKind.Organization && DevelopmentRows.IssuerRelations.Contains(s.Relation))
            .SelectMany(s => byLabel[SubjectKey.Normalize(s.Label)].Select(m => new DevelopmentIssuer(m.Symbol, s.Relation, draft.Url,
                StoredText.Cut($"{s.Relation}: {s.Label}", DevelopmentIssuer.MaxLocatorLength), IssuerBasis.Alias))));
        DevelopmentRows.Index(development, draft.Subjects.Select(s => s.Label), issuerNames);
    }

    /// <summary>
    /// Rule domains replace the stored ones, except that domains of curated links stay: a reviewed record keeps
    /// the domains its review gave it.
    /// </summary>
    private static void Classify(Development development, DevelopmentClassification classification, int revision)
    {
        var associations = DevelopmentRows.Associations(classification.Associations);
        development.ReplaceStructures(AssociationBasis.Rule, DevelopmentRows.Structures(AssociationBasis.Rule, associations), ExploreTaxonomy.LensOf);
        var domains = (classification.Domains ?? []).Where(ExploreTaxonomy.IsDomain);
        if (development.Structures.Any(s => s.Basis == AssociationBasis.Curated))
            domains = domains.Concat(development.Domains);
        development.Classify(domains, revision, classification.Study);
    }

    /// <summary>
    /// A record from an SEC filing names its company by the filer's CIK (<see cref="DevelopmentFacts.Cik"/>): it links to
    /// every issuer with that CIK (basis <see cref="IssuerBasis.Cik"/>), never by name. Other records have no CIK links.
    /// </summary>
    private static void LinkFiler(Development development, DevelopmentDraft draft, ILookup<string, string> filers)
    {
        var cik = FilerCik(draft);
        if (cik is null && development.Issuers.All(i => i.Basis != IssuerBasis.Cik))
            return;
        development.ReplaceIssuers(IssuerBasis.Cik, cik is null
            ? []
            : filers[cik].Select(symbol => new DevelopmentIssuer(symbol, FilerRole, draft.Url, $"{FilerRole}: CIK {cik}", IssuerBasis.Cik)));
    }

    /// <summary>Whether a stored record's CIK links are the issuers that have its CIK now.</summary>
    private static bool FilerLinked(Development development, DevelopmentDraft draft, ILookup<string, string> filers)
    {
        if (FilerCik(draft) is not { } cik)
            return true;
        var linked = development.Issuers.Where(i => i.Basis == IssuerBasis.Cik).Select(i => i.Symbol).ToHashSet(StringComparer.Ordinal);
        // A symbol another basis already holds stays with it (ReplaceIssuers), so it doesn't count as missing.
        var others = development.Issuers.Where(i => i.Basis != IssuerBasis.Cik).Select(i => i.Symbol);
        return linked.SetEquals(filers[cik].Except(others, StringComparer.Ordinal));
    }

    public const string FilerRole = "Filer";

    /// <summary>The CIK (10 digits) of the company that filed what a record comes from, or null.</summary>
    private static string? FilerCik(DevelopmentDraft draft) =>
        draft.Facts?[DevelopmentFacts.Cik] is JsonValue value && value.TryGetValue<string>(out var cik)
        && cik.Length == 10 && cik.All(char.IsAsciiDigit)
            ? cik
            : null;

    /// <summary>The symbols of the issuers with each of <paramref name="ciks"/>.</summary>
    private async Task<ILookup<string, string>> FilersAsync(IReadOnlyCollection<string> ciks, CancellationToken ct)
    {
        if (ciks.Count == 0)
            return Array.Empty<(string Cik, string Symbol)>().ToLookup(f => f.Cik, f => f.Symbol);
        var rows = await db.Issuers.AsNoTracking().Where(i => i.Cik != null && ciks.Contains(i.Cik))
            .Select(i => new { Cik = i.Cik!, i.Symbol }).ToListAsync(ct);
        return rows.ToLookup(r => r.Cik, r => r.Symbol, StringComparer.Ordinal);
    }

    private static IEnumerable<string> IssuerLabels(DevelopmentDraft draft) =>
        draft.Subjects.Where(s => s.Kind == SubjectKind.Organization && DevelopmentRows.IssuerRelations.Contains(s.Relation)).Select(s => s.Label);

    private async Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            await DevelopmentRows.LockAsync(db, ct);
            return await work();
        }
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await DevelopmentRows.LockAsync(db, ct);
            var result = await work();
            await transaction.CommitAsync(ct);
            return result;
        });
    }
}

/// <summary>Exact matches of normalized organization names on the issuers' aliases.</summary>
public sealed class IssuerDirectory(IntelligenceDbContext db) : IIssuerDirectory
{
    public async Task<IReadOnlyList<IssuerMatch>> MatchAsync(IReadOnlyCollection<string> labels, CancellationToken cancellationToken = default)
    {
        if (labels.Count == 0)
            return [];
        var wanted = labels.Where(l => !string.IsNullOrWhiteSpace(l)).GroupBy(SubjectKey.Normalize).ToDictionary(g => g.Key, g => g.First());
        var all = await db.Issuers.AsNoTracking().ToListAsync(cancellationToken);
        return all
            .SelectMany(i => i.Aliases.Select(SubjectKey.Normalize).Distinct()
                .Where(wanted.ContainsKey)
                .Select(alias => new IssuerMatch(i.Symbol, i.Exchange, i.Name, wanted[alias])))
            .ToList();
    }
}
