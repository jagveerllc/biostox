using Biostox.Domain;
using System.Text.Json;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Names;
using Biostox.Application.Explore.Store;
using Biostox.Domain.Catalogs;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Ingestion;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Biostox.Infrastructure.Intelligence;

/// <summary>
/// Explore's queries in SQL. Filters and counts read the row's <c>FacetKeys</c> and <c>CellKeys</c>, which the
/// <c>(EventDate desc, Id)</c> index carries, so a count over the whole store is one index-only pass with one
/// <c>unnest</c> per row and a <c>GROUP BY</c>; the text search uses the GIN index on <c>SearchVector</c>, and the
/// subject and place filters the child tables' indexes.
/// </summary>
public sealed class ExploreReader(IntelligenceDbContext db) : IExploreReader
{
    private const int CardSummaryLength = 280;

    /// <summary>A record's page shows its newest changes, at most this many.</summary>
    public const int DevelopmentPageChanges = 50;

    /// <summary>The most PubMed articles a study's page lists, newest first.</summary>
    public const int DevelopmentPagePublications = 50;

    public async Task<ExplorePage> PageAsync(ExploreCriteria criteria, bool best, ExploreCursor? after, int take, CancellationToken cancellationToken)
    {
        var sql = new Sql();
        var where = sql.Where(criteria);
        var order = "d.\"EventDate\" DESC, d.\"Id\" ASC";
        var offset = "";
        if (best)
        {
            order = $"ts_rank(d.\"SearchVector\", {sql.TextQuery(criteria, t => t.RankText)}) DESC, {order}";
            offset = $"OFFSET {sql.Add(after?.Offset ?? 0, NpgsqlDbType.Integer)}";
        }
        else if (after is not null)
        {
            var date = sql.Add(after.Date, NpgsqlDbType.Date);
            var id = sql.Add(after.Id, NpgsqlDbType.Text);
            where += $" AND (d.\"EventDate\" < {date} OR (d.\"EventDate\" = {date} AND d.\"Id\" > {id}))";
        }
        var query = $"""
            SELECT {CardRow.Columns} FROM "Developments" d
            WHERE {where}
            ORDER BY {order}
            {offset} LIMIT {sql.Add(take + 1, NpgsqlDbType.Integer)}
            """;
        var rows = await db.Database.SqlQueryRaw<CardRow>(query, sql.Parameters).ToListAsync(cancellationToken);
        return new ExplorePage(rows.Take(take).Select(r => r.ToCard()).ToList(), rows.Count > take);
    }

    public async Task<IReadOnlyList<ExploreExportRow>> ExportAsync(ExploreCriteria criteria, int take, CancellationToken cancellationToken)
    {
        var sql = new Sql();
        var query = $"""
            SELECT {CardRow.Columns}, d."Url", d."Facts"::text AS "FactsJson", d."FirstSeenAt" FROM "Developments" d
            WHERE {sql.Where(criteria)}
            ORDER BY d."EventDate" DESC, d."Id" ASC
            LIMIT {sql.Add(take, NpgsqlDbType.Integer)}
            """;
        var rows = await db.Database.SqlQueryRaw<ExportRow>(query, sql.Parameters).ToListAsync(cancellationToken);
        return rows.Select(r => new ExploreExportRow(r.ToCard(), r.Url, r.FactsJson, r.FirstSeenAt)).ToList();
    }

    public async Task<ExploreCounts> CountsAsync(ExploreCriteria criteria, CancellationToken cancellationToken)
    {
        // The facets count every lens, whichever the page is for.
        var lens = criteria.Lens is null ? Development.NetworkFacet : LensKey(criteria.Lens);
        criteria = criteria with { Lens = null };
        var counts = await KeyCountsAsync(criteria, null, cancellationToken);
        var domains = criteria.Domains.Count == 0
            ? counts
            : await KeyCountsAsync(criteria.WithoutDomains(), Development.DomainFacet, cancellationToken);
        var kinds = criteria.KindList.Count == 0
            ? counts
            : await KeyCountsAsync(criteria.WithoutKinds(), Development.KindFacet, cancellationToken);
        var study = new Dictionary<string, int>();
        foreach (var group in StudyFilters.All.GroupBy(f => f.Group))
        {
            var own = criteria.StudyGroups.Contains(group.Key)
                ? await KeyCountsAsync(criteria.WithoutStudyGroup(group.Key), Development.StudyFacet, cancellationToken)
                : counts;
            foreach (var value in group)
                study[value.Id] = own.GetValueOrDefault(Development.StudyFacet + value.Id);
        }

        var symbols = counts.Keys.Where(k => k.StartsWith(Development.CompanyFacet, StringComparison.Ordinal))
            .Select(k => k[Development.CompanyFacet.Length..]).ToList();
        var issuers = await db.Issuers.AsNoTracking().Where(i => symbols.Contains(i.Symbol)).ToDictionaryAsync(i => i.Symbol, cancellationToken);

        var lenses = ExploreTaxonomy.Lenses.ToDictionary(l => l.Id, l => counts.GetValueOrDefault(LensKey(l.Id)));
        var facets = new ExploreFacets(
            lenses,
            ExploreTaxonomy.Structures.ToDictionary(s => s.Id, s => counts.GetValueOrDefault(Development.StructureFacet + s.Id)),
            ExploreTaxonomy.Domains.ToDictionary(d => d.Id, d => domains.GetValueOrDefault(Development.DomainFacet + d.Id)),
            symbols.Where(issuers.ContainsKey)
                .Select(s => new ExploreCompanyCount(s, issuers[s].Exchange, issuers[s].Name, counts[Development.CompanyFacet + s]))
                .OrderByDescending(c => c.Count).ThenBy(c => c.Symbol, StringComparer.Ordinal).ToList(),
            RecordKinds.All.ToDictionary(k => k.Id, k => kinds.GetValueOrDefault(Development.KindFacet + k.Id)),
            study);
        return new ExploreCounts(counts.GetValueOrDefault(lens), facets);
    }

    /// <summary>The facet key a lens's records carry.</summary>
    private static string LensKey(string lens) => lens switch
    {
        ExploreTaxonomy.Markets => Development.MarketsFacet,
        ExploreTaxonomy.Globe => Development.GlobeFacet,
        ExploreTaxonomy.Network => Development.NetworkFacet,
        _ => Development.LensFacet + lens
    };

    public async Task<ExploreSubjectsPage> SubjectsAsync(ExploreCriteria criteria, string? search, SubjectKind? kind, int offset, int take,
        CancellationToken cancellationToken)
    {
        var sql = new Sql();
        var where = sql.Where(criteria);
        var (match, exact) = search is null ? ("true", "false") : SubjectMatch(sql, search);
        var kindFilter = kind is null ? "true" : $"m.\"Kind\" = {sql.Add(kind.Value.ToString(), NpgsqlDbType.Text)}";
        var stoplisted = Stoplisted(sql, "s");
        // Unfiltered (Network's default, all time), every link counts: the (SubjectId, DevelopmentId) index then gives
        // the counts in order without joining the store, about five times faster at 250,000 developments.
        var links = criteria.Unfiltered ? "\"DevelopmentSubjects\" ds" : "\"DevelopmentSubjects\" ds JOIN f ON f.\"Id\" = ds.\"DevelopmentId\"";
        var query = $"""
            WITH f AS (SELECT d."Id" FROM "Developments" d WHERE {where}),
            c AS (
                SELECT ds."SubjectId", count(DISTINCT ds."DevelopmentId")::int AS n
                FROM {links}
                WHERE {(search is null ? "true" : $"""ds."SubjectId" IN (SELECT s."Id" FROM "Subjects" s WHERE {match})""")}
                GROUP BY ds."SubjectId"),
            m AS MATERIALIZED (
                SELECT s."Id", s."Label", s."Kind", c.n, {stoplisted} AS stop, {exact} AS exact
                FROM c JOIN "Subjects" s ON s."Id" = c."SubjectId")
            SELECT 'kind' AS "Row", m."Kind" AS "Id", '' AS "Label", m."Kind" AS "Kind", count(*)::int AS "Count" FROM m GROUP BY m."Kind"
            UNION ALL
            (SELECT 'item', m."Id", m."Label", m."Kind", m.n FROM m WHERE {kindFilter}
             ORDER BY m.exact DESC, m.stop, m.n DESC, m."Label", m."Id"
             OFFSET {sql.Add(offset, NpgsqlDbType.Integer)} LIMIT {sql.Add(take, NpgsqlDbType.Integer)})
            """;
        var rows = await db.Database.SqlQueryRaw<SubjectRow>(query, sql.Parameters).ToListAsync(cancellationToken);
        var kindCounts = rows.Where(r => r.Row == "kind").ToDictionary(r => r.Kind, r => r.Count);
        var total = kind is null ? kindCounts.Values.Sum() : kindCounts.GetValueOrDefault(kind.Value.ToString());
        var items = rows.Where(r => r.Row == "item").ToList();
        var others = await db.OtherNamesAsync(items.Select(r => r.Id).ToList(), search, cancellationToken);
        return new ExploreSubjectsPage(total,
            items.Select(r => new ExploreSubjectCount(r.Id, r.Label, Enum.Parse<SubjectKind>(r.Kind), r.Count, [.. others[r.Id]])).ToList(), kindCounts);
    }

    /// <summary>
    /// The subjects <paramref name="search"/> finds by their label, a known name or the way a record writes one, and those
    /// it names exactly. A short text must be a whole name: "MS" is no part of one.
    /// </summary>
    private static (string Match, string Exact) SubjectMatch(Sql sql, string search)
    {
        var part = sql.Add("%" + EscapeLike(search) + "%", NpgsqlDbType.Text);
        var key = SubjectNameKey.Of(search);
        var name = sql.Add(key.Length > 3 ? "%" + key + "%" : key, NpgsqlDbType.Text);
        return ($"""
            (s."Label" ILIKE {part} OR s."Id" IN (
                SELECT n."SubjectId" FROM "SubjectNames" n WHERE n."Key" LIKE {name} AND n."Key" <> ''
                UNION ALL SELECT a."SameAsId" FROM "Subjects" a WHERE a."Label" ILIKE {part} AND a."SameAsId" IS NOT NULL))
            """,
            $"""(s."Id" IN (SELECT n."SubjectId" FROM "SubjectNames" n WHERE n."Key" = {sql.Add(key, NpgsqlDbType.Text)}))""");
    }

    public async Task<ExploreSubjectCount?> SubjectAsync(string id, CancellationToken cancellationToken)
    {
        if (await SubjectIdAsync(id, cancellationToken) is not { } known)
            return null;
        var subject = await db.Subjects.AsNoTracking().SingleAsync(s => s.Id == known, cancellationToken);
        var others = await db.OtherNamesAsync([known], null, cancellationToken);
        return new ExploreSubjectCount(subject.Id, subject.Label, subject.Kind, 0, [.. others[known]]);
    }

    public async Task<IReadOnlyList<DrugApproval>> ApprovalsAsync(string subject, CancellationToken cancellationToken)
    {
        var approvals = await db.Developments.AsNoTracking()
            .Where(d => d.Kind == DevelopmentKind.Approval && d.Subjects.Any(s => s.SubjectId == subject))
            .OrderByDescending(d => d.EventDate).ThenBy(d => d.Id)
            .Select(d => new { d.Id, d.EventDate, d.Facts }).ToListAsync(cancellationToken);
        return approvals.Select(a =>
        {
            using var facts = JsonDocument.Parse(a.Facts);
            var root = facts.RootElement;
            return root.Text(DevelopmentFacts.ApplicationNumber) is { } number
                ? new DrugApproval(a.Id, number, a.EventDate, root.Texts(DevelopmentFacts.Products), root.Items(DevelopmentFacts.ActiveIngredients).Count(),
                    root.Texts(DevelopmentFacts.Indications), root.Text(DevelopmentFacts.LabelUrl), SourceJson.Date(root.Text(DevelopmentFacts.LabelDate)))
                : null;
        }).OfType<DrugApproval>().ToList();
    }

    public async Task<Landscape> LandscapeAsync(ExploreCriteria criteria, SubjectKind rows, int take, CancellationToken cancellationToken)
    {
        var phases = StudyFilters.Phases.Select(f => f.Id).ToList();
        var sql = new Sql();
        var where = sql.Where(criteria);
        var keys = phases.Select(p => sql.Add(Development.StudyFacet + p, NpgsqlDbType.Text)).ToList();
        var own = sql.Add(new[] { criteria.Subject, criteria.With }.OfType<string>().ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
        // A study can name an organization twice, as its sponsor and as a collaborator, so each pair counts once.
        var query = $"""
            WITH f AS MATERIALIZED (SELECT d."Id", d."FacetKeys" AS keys FROM "Developments" d WHERE {where}),
            named AS (
                SELECT DISTINCT ds."SubjectId", f."Id", f.keys FROM f JOIN "DevelopmentSubjects" ds ON ds."DevelopmentId" = f."Id"
                WHERE ds."SubjectId" <> ALL({own})),
            r AS (
                SELECT s."Id", s."Label", count(*)::int AS "Studies",
                       ARRAY[{string.Join(", ", keys.Select(k => $"count(*) FILTER (WHERE {k} = ANY(keys))"))}]::int[] AS "Phases",
                       (count(*) FILTER (WHERE NOT keys && ARRAY[{string.Join(", ", keys)}]))::int AS "NoPhase"
                FROM named JOIN "Subjects" s ON s."Id" = named."SubjectId"
                WHERE s."Kind" = {sql.Add(rows.ToString(), NpgsqlDbType.Text)} AND NOT {Stoplisted(sql, "s")}
                GROUP BY s."Id", s."Label")
            SELECT (SELECT count(*)::int FROM f) AS "AllStudies", (SELECT count(*)::int FROM r) AS "Total", top.*
            FROM (SELECT 1) one LEFT JOIN LATERAL (
                SELECT * FROM r ORDER BY r."Studies" DESC, r."Label", r."Id" LIMIT {sql.Add(take, NpgsqlDbType.Integer)}) top ON true
            """;
        var found = await db.Database.SqlQueryRaw<StudiedRow>(query, sql.Parameters).ToListAsync(cancellationToken);
        return new Landscape(found[0].AllStudies, found[0].Total, found.Where(r => r.Id is not null)
            .Select(r => new LandscapeRow(r.Id!, r.Label!, rows, r.Studies!.Value, phases.Zip(r.Phases!).ToDictionary(p => p.First, p => p.Second), r.NoPhase!.Value))
            .ToList());
    }

    public async Task<Funding> FundingAsync(ExploreCriteria criteria, FundingSort sort, int take, CancellationToken cancellationToken)
    {
        var sql = new Sql();
        var where = sql.Where(criteria);
        const string sums = """
            count(*)::int AS "Awards",
            count(*) FILTER (WHERE source = 'nih')::int AS "NihAwards", count(amount) FILTER (WHERE source = 'nih')::int AS "NihReported",
            sum(amount) FILTER (WHERE source = 'nih') AS "NihUsd",
            count(*) FILTER (WHERE source = 'nsf')::int AS "NsfAwards", count(amount) FILTER (WHERE source = 'nsf')::int AS "NsfReported",
            sum(amount) FILTER (WHERE source = 'nsf') AS "NsfUsd",
            min(day) AS "From", max(day) AS "Through"
            """;
        var first = sort switch { FundingSort.Nih => "\"NihUsd\" DESC NULLS LAST,", FundingSort.Nsf => "\"NsfUsd\" DESC NULLS LAST,", _ => "" };
        var query = $"""
            WITH f AS MATERIALIZED (
                SELECT d."Id", d."EventDate" AS day, d."SourceKey" AS source,
                       CASE WHEN jsonb_typeof(d."Facts"->'amount') = 'number' THEN (d."Facts"->>'amount')::numeric END AS amount
                FROM "Developments" d WHERE {where}),
            named AS (
                SELECT DISTINCT s."Id" AS subject, s."Label" AS label, f.* FROM f JOIN "DevelopmentSubjects" ds ON ds."DevelopmentId" = f."Id"
                JOIN "Subjects" s ON s."Id" = ds."SubjectId" WHERE s."Kind" = 'Organization'),
            r AS MATERIALIZED (SELECT subject, label, {sums} FROM named GROUP BY subject, label),
            top AS MATERIALIZED (
                SELECT row_number() OVER (ORDER BY {first} "Awards" DESC, label, subject)::int AS n, r.* FROM r ORDER BY n LIMIT {sql.Add(take, NpgsqlDbType.Integer)}),
            located AS (
                SELECT DISTINCT ON (subject) subject, p."Label" AS place FROM named JOIN top USING (subject)
                JOIN "DevelopmentPlaces" p ON p."DevelopmentId" = named."Id"
                GROUP BY subject, p."Label" ORDER BY subject, count(*) DESC, p."Label")
            SELECT 0 AS "Order", NULL AS "Id", NULL AS "Label", NULL AS "Place", (SELECT count(*)::int FROM r) AS "Total", {sums} FROM f
            UNION ALL
            SELECT n, subject, label, place, 0,
                "Awards", "NihAwards", "NihReported", "NihUsd", "NsfAwards", "NsfReported", "NsfUsd", "From", "Through" FROM top LEFT JOIN located USING (subject)
            ORDER BY "Order"
            """;
        var found = await db.Database.SqlQueryRaw<FundedRow>(query, sql.Parameters).ToListAsync(cancellationToken);
        var all = found[0];
        return new Funding(all.Awards, all.Total, all.Nih, all.Nsf, all.From, all.Through,
            found.Skip(1).Select(r => new FundingRow(r.Id!, r.Label!, r.Place, r.Awards, r.Nih, r.Nsf, r.Through!.Value)).ToList());
    }

    public async Task<ExplorePlacesResult> PlacesAsync(ExploreCriteria criteria, int maxCells, CancellationToken cancellationToken)
    {
        var sql = new Sql();
        var where = sql.Where(criteria);
        var query = $"""
            SELECT k AS "Key", count(*)::int AS "Count" FROM "Developments" d, unnest(d."CellKeys") k
            WHERE {where} GROUP BY k ORDER BY count(*) DESC, k LIMIT {sql.Add(maxCells, NpgsqlDbType.Integer)}
            """;
        var cells = await db.Database.SqlQueryRaw<KeyCount>(query, sql.Parameters).ToListAsync(cancellationToken);
        var located = new Sql();
        var count = $"SELECT count(*)::int AS \"Value\" FROM \"Developments\" d WHERE {located.Where(criteria)} AND cardinality(d.\"CellKeys\") > 0";
        var locatedCount = await db.Database.SqlQueryRaw<int>(count, located.Parameters).SingleAsync(cancellationToken);
        if (cells.Count == 0)
            return new ExplorePlacesResult(locatedCount, []);

        var keys = cells.Select(c => c.Key).ToArray();
        var metadata = await db.Database.SqlQueryRaw<CellRow>(
            """
            SELECT pc."CellKey" AS "Key", pc."Label", pc."Latitude", pc."Longitude"
            FROM unnest(@cells) AS c("Key") JOIN "PlaceCells" pc ON pc."CellKey" = c."Key"
            """, new NpgsqlParameter("cells", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = keys })
            .ToDictionaryAsync(r => r.Key, cancellationToken);
        return new ExplorePlacesResult(locatedCount, cells.Select(c => metadata.TryGetValue(c.Key, out var m)
            ? new ExplorePlaceCell(c.Key, Math.Round(m.Latitude, 4), Math.Round(m.Longitude, 4), c.Count, m.Label)
            : CellCenter(c.Key, c.Count)).ToList());
    }

    public async Task<IReadOnlyList<ExplorePlace>> CellAsync(ExploreCriteria criteria, string cellKey, CancellationToken cancellationToken)
    {
        var sql = new Sql();
        var where = sql.Where(criteria);
        var query = $"""
            SELECT p."PlaceKey" AS "Key", mode() WITHIN GROUP (ORDER BY p."Label") AS "Label", count(DISTINCT p."DevelopmentId")::int AS "Count"
            FROM "DevelopmentPlaces" p
            WHERE p."CellKey" = {sql.Add(cellKey, NpgsqlDbType.Text)}
              AND p."DevelopmentId" IN (SELECT d."Id" FROM "Developments" d WHERE {where})
            GROUP BY p."PlaceKey" ORDER BY 3 DESC, 1 LIMIT 500
            """;
        var rows = await db.Database.SqlQueryRaw<PlaceRow>(query, sql.Parameters).ToListAsync(cancellationToken);
        return rows.Select(r => new ExplorePlace(r.Key, r.Label, r.Count)).ToList();
    }

    public async Task<DevelopmentPage?> DevelopmentAsync(string id, CancellationToken cancellationToken)
    {
        var d = await db.Developments.AsNoTracking()
            .Include(x => x.Structures).Include(x => x.Subjects).Include(x => x.Places).Include(x => x.Issuers)
            .AsSplitQuery()
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (d is null)
            return null;

        var subjectIds = d.Subjects.SelectMany(s => new[] { s.SubjectId, s.NameId }).Distinct().ToList();
        var subjects = await db.Subjects.AsNoTracking().Where(s => subjectIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, cancellationToken);
        var symbols = d.Issuers.Select(i => i.Symbol).ToList();
        var issuers = await db.Issuers.AsNoTracking().Where(i => symbols.Contains(i.Symbol)).ToDictionaryAsync(i => i.Symbol, cancellationToken);
        var related = await RelatedAsync(id, cancellationToken);
        var changes = await db.DevelopmentChanges.AsNoTracking().Where(c => c.DevelopmentId == id)
            .OrderByDescending(c => c.DetectedAt).ThenByDescending(c => c.Id).Take(DevelopmentPageChanges)
            .Select(c => new DevelopmentChangeView(c.Field, c.Before, c.After, c.DetectedAt)).ToListAsync(cancellationToken);
        var publications = d.Kind == DevelopmentKind.ClinicalStudy
            ? await db.StudyPublications.AsNoTracking().Where(p => p.DevelopmentId == id)
                .OrderBy(p => p.PublishedOn == null).ThenByDescending(p => p.PublishedOn).ThenByDescending(p => p.FirstSeenAt).ThenBy(p => p.Pmid)
                .Take(DevelopmentPagePublications)
                .Select(p => new StudyPublicationView(p.Pmid, p.Title, p.Journal, p.PublishedOn, p.Doi, p.FirstSeenAt))
                .ToListAsync(cancellationToken)
            : null;

        using var facts = JsonDocument.Parse(d.Facts);
        return new DevelopmentPage(
            d.Id, d.Kind, d.Title, d.EventDate, d.Summary, d.Url, d.Publisher, d.License, d.FirstSeenAt, d.ChangedAt, d.Domains,
            facts.RootElement.Clone(),
            new DevelopmentEvidenceView(d.EvidenceText, d.EvidenceKind, d.EvidenceLocator),
            d.Structures.OrderBy(s => s.Basis == AssociationBasis.Curated ? 0 : s.Basis == AssociationBasis.Rule ? 1 : 2)
                .ThenBy(s => s.StructureId, StringComparer.Ordinal)
                .Select(s => new DevelopmentAssociationView(s.StructureId, ExploreTaxonomy.LensOf(s.StructureId) ?? "", s.Basis, s.Role,
                    s.Context, s.Explanation, s.Locator, s.MatchedText)).ToList(),
            d.Subjects.Select(s => Written(s, subjects[s.NameId], subjects[s.SubjectId])).ToList(),
            d.Places.OrderBy(p => p.Ordinal)
                .Select(p => new DevelopmentPlaceView(p.PlaceKey, p.Label, p.Latitude, p.Longitude, p.Role, p.Context, p.Precision)).ToList(),
            d.Issuers.Where(i => issuers.ContainsKey(i.Symbol)).OrderBy(i => i.Symbol, StringComparer.Ordinal)
                .Select(i => new DevelopmentCompanyView(i.Symbol, issuers[i.Symbol].Exchange, issuers[i.Symbol].Name, i.Role, i.SourceUrl, i.Basis)).ToList(),
            Enrichment(d.Enrichment),
            "",
            related,
            changes) { Publications = publications };
    }

    private static DevelopmentSubjectView Written(DevelopmentSubject link, Subject name, Subject subject) =>
        new(subject.Id, name.Label, name.Kind, link.Relation,
            SubjectNameKey.Of(name.Label) == SubjectNameKey.Of(subject.Label) ? null : subject.Label);

    /// <summary>
    /// Records per source and how many are new: first seen after <paramref name="newSince"/> and after the source's
    /// backfill (<see cref="SourceState.BackfilledAt"/>; none while its first run is going). bio.tools counts the
    /// Catalogs entries it added, PubMed the articles it added to studies.
    /// </summary>
    public async Task<IReadOnlyList<ExploreSourceActivity>> SourcesAsync(DateTimeOffset newSince, CancellationToken cancellationToken)
    {
        var totals = await db.Developments.AsNoTracking().GroupBy(d => d.SourceKey)
            .Select(g => new { Key = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        var since = newSince.ToUniversalTime();
        var fresh = await (
                from d in db.Developments.AsNoTracking()
                join s in db.SourceStates.AsNoTracking() on d.SourceKey equals s.Key
                where !d.IsBackfill && d.FirstSeenAt > since && s.BackfilledAt != null && d.FirstSeenAt > s.BackfilledAt
                group d by d.SourceKey into g
                select new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);
        var states = (await SourceStatesAsync(cancellationToken)).ToDictionary(s => s.Key);

        var articles = db.StudyPublications.AsNoTracking();
        totals[ExploreSources.PubMedKey] = await articles.CountAsync(cancellationToken);
        fresh[ExploreSources.PubMedKey] = states.GetValueOrDefault(ExploreSources.PubMedKey)?.BackfilledAt is { } swept
            ? await articles.CountAsync(p => p.FirstSeenAt > since && p.FirstSeenAt > swept, cancellationToken)
            : 0;

        var entries = db.CatalogItems.AsNoTracking().Where(i => i.Origin == CatalogOrigins.BioTools);
        totals[ExploreSources.BioToolsKey] = await entries.CountAsync(cancellationToken);
        fresh[ExploreSources.BioToolsKey] = states.GetValueOrDefault(ExploreSources.BioToolsKey)?.BackfilledAt is { } backfilled
            ? await entries.CountAsync(i => i.CreatedAt > since && i.CreatedAt > backfilled, cancellationToken)
            : 0;
        return totals.Keys.Union(states.Keys)
            .Select(key => new ExploreSourceActivity(key, totals.GetValueOrDefault(key), fresh.GetValueOrDefault(key), states.GetValueOrDefault(key)))
            .ToList();
    }

    public async Task<IReadOnlyList<SourceState>> SourceStatesAsync(CancellationToken cancellationToken) =>
        await db.SourceStates.AsNoTracking().ToListAsync(cancellationToken);

    public Task<IReadOnlyList<SearchTerm>> SearchTermsAsync(string query, CancellationToken cancellationToken) =>
        db.SearchTermsAsync(query, cancellationToken);

    public Task<string?> SubjectIdAsync(string id, CancellationToken cancellationToken) =>
        db.Subjects.Where(s => s.Id == id).Select(s => s.SameAsId ?? s.Id).SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<string, string>> SubjectLabelsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? new Dictionary<string, string>()
            : await db.Subjects.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Label, cancellationToken);

    public Task<bool> PlaceExistsAsync(string placeKey, CancellationToken cancellationToken) =>
        db.DevelopmentPlaces.AnyAsync(p => p.PlaceKey == placeKey, cancellationToken);

    /// <summary>
    /// Up to six developments sharing the most subjects, leaving out the stoplist (<see cref="SubjectStoplist"/>) and
    /// feed publishers (a publisher names every item of its feed), so the list can be empty. Each subject contributes
    /// at most its 500 newest-id developments, so a subject named everywhere can't make this scan the store.
    /// </summary>
    private async Task<IReadOnlyList<ExploreCard>> RelatedAsync(string id, CancellationToken cancellationToken)
    {
        var sql = new Sql();
        var self = sql.Add(id, NpgsqlDbType.Text);
        var publisher = sql.Add(DraftSubject.PublisherRelation, NpgsqlDbType.Text);
        var query = $"""
            WITH shared AS (
                SELECT o."DevelopmentId", count(*) AS n
                FROM (SELECT DISTINCT own."SubjectId" FROM "DevelopmentSubjects" own JOIN "Subjects" sj ON sj."Id" = own."SubjectId"
                      WHERE own."DevelopmentId" = {self} AND own."Relation" <> {publisher} AND NOT {Stoplisted(sql, "sj")}) s
                CROSS JOIN LATERAL (
                    SELECT DISTINCT ds."DevelopmentId" FROM "DevelopmentSubjects" ds
                    WHERE ds."SubjectId" = s."SubjectId" AND ds."DevelopmentId" <> {self} AND ds."Relation" <> {publisher}
                    ORDER BY ds."DevelopmentId" DESC LIMIT 500) o
                GROUP BY o."DevelopmentId")
            SELECT {CardRow.Columns} FROM shared JOIN "Developments" d ON d."Id" = shared."DevelopmentId"
            ORDER BY shared.n DESC, d."EventDate" DESC, d."Id"
            LIMIT 6
            """;
        var rows = await db.Database.SqlQueryRaw<CardRow>(query, sql.Parameters).ToListAsync(cancellationToken);
        return rows.Select(r => r.ToCard()).ToList();
    }

    /// <summary><see cref="SubjectStoplist"/> as a predicate on the <c>Subjects</c> row <paramref name="alias"/>.</summary>
    internal static string Stoplisted(Sql sql, string alias)
    {
        var interventions = sql.Add(SubjectStoplist.Interventions.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
        var pattern = sql.Add(SubjectStoplist.InterventionPattern, NpgsqlDbType.Text);
        var conditions = sql.Add(SubjectStoplist.Conditions.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
        return $"""
            (({alias}."Kind" = 'Intervention' AND ({alias}."NormalizedLabel" = ANY({interventions}) OR {alias}."NormalizedLabel" ~ {pattern}))
             OR ({alias}."Kind" = 'Condition' AND {alias}."NormalizedLabel" = ANY({conditions})))
            """;
    }

    private async Task<Dictionary<string, int>> KeyCountsAsync(ExploreCriteria criteria, string? prefix, CancellationToken cancellationToken)
    {
        var sql = new Sql();
        var where = sql.Where(criteria);
        if (prefix is not null)
            where += $" AND starts_with(k, {sql.Add(prefix, NpgsqlDbType.Text)})";
        var query = $"""SELECT k AS "Key", count(*)::int AS "Count" FROM "Developments" d, unnest(d."FacetKeys") k WHERE {where} GROUP BY k""";
        var rows = await db.Database.SqlQueryRaw<KeyCount>(query,
            sql.Parameters).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Key, r => r.Count, StringComparer.Ordinal);
    }

    private static DevelopmentEnrichmentView? Enrichment(string? json)
    {
        if (json is null)
            return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            return new DevelopmentEnrichmentView(root.GetProperty("provider").GetString() ?? "", root.GetProperty("model").GetString() ?? "",
                root.GetProperty("promptVersion").GetString() ?? "", root.GetProperty("processedAt").GetDateTimeOffset());
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>A cell whose summary row isn't there (a write in flight): its center, unlabeled.</summary>
    private static ExplorePlaceCell CellCenter(string key, int count)
    {
        var parts = key.Split(',');
        return new ExplorePlaceCell(key, double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
            double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), count, "");
    }

    internal static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    /// <summary>The summary cut at a word to at most 280 characters, with an ellipsis when cut.</summary>
    internal static string CardSummary(string summary)
    {
        if (summary.Length <= CardSummaryLength)
            return summary;
        var cut = StoredText.Cut(summary, CardSummaryLength - 1);
        var space = cut.LastIndexOf(' ');
        if (space > CardSummaryLength / 2)
            cut = cut[..space];
        return cut.TrimEnd(' ', ',', ';', ':', '.') + "…";
    }

    /// <summary>Parameters and the WHERE clause for <see cref="ExploreCriteria"/>.</summary>
    internal sealed class Sql
    {
        private readonly List<NpgsqlParameter> _parameters = [];

        public object[] Parameters => _parameters.ToArray<object>();

        public string Add(object value, NpgsqlDbType type)
        {
            var name = "p" + _parameters.Count;
            _parameters.Add(new NpgsqlParameter(name, type) { Value = value });
            return "@" + name;
        }

        /// <summary>The text search: every part of it, each by <paramref name="text"/>.</summary>
        public string TextQuery(ExploreCriteria c, Func<SearchTerm, string> text) =>
            $"({string.Join(" && ", (c.Terms ?? [new SearchTerm(c.Query!)]).Select(t => $"websearch_to_tsquery('english'::regconfig, {Add(text(t), NpgsqlDbType.Text)})"))})";

        public string Where(ExploreCriteria c)
        {
            var clauses = new List<string> { "true" };
            if (c.Since is { } since)
                clauses.Add($"d.\"EventDate\" >= {Add(since, NpgsqlDbType.Date)}");
            if (c.Until is { } until)
                clauses.Add($"d.\"EventDate\" <= {Add(until, NpgsqlDbType.Date)}");
            var required = new List<string>();
            if (c.Structure is not null)
                required.Add(Development.StructureFacet + c.Structure);
            if (c.Company is not null)
                required.Add(Development.CompanyFacet + c.Company);
            if (c.Lens is not null and not ExploreTaxonomy.Network)
                required.Add(LensKey(c.Lens));
            if (required.Count > 0)
                clauses.Add($"d.\"FacetKeys\" @> {Add(required.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text)}");
            void Any(string facet, IEnumerable<string> values) =>
                clauses.Add($"d.\"FacetKeys\" && {Add(values.Select(x => facet + x).ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text)}");
            if (c.Domains.Count > 0)
                Any(Development.DomainFacet, c.Domains);
            if (c.KindList.Count > 0)
                Any(Development.KindFacet, c.KindList);
            foreach (var group in c.StudyGroups)
                Any(Development.StudyFacet, group);
            if (c.Query is not null)
                clauses.Add($"d.\"SearchVector\" @@ {TextQuery(c, t => t.Text)}");
            // A saved view or an old link can have the id of a name that means another subject by now.
            foreach (var subject in new[] { c.Subject, c.With }.OfType<string>())
                clauses.Add($"""
                    d."Id" IN (SELECT ds."DevelopmentId" FROM "DevelopmentSubjects" ds
                               WHERE ds."SubjectId" = (SELECT coalesce(s."SameAsId", s."Id") FROM "Subjects" s WHERE s."Id" = {Add(subject, NpgsqlDbType.Text)}))
                    """);
            if (c.Place is not null)
                clauses.Add($"d.\"Id\" IN (SELECT dp.\"DevelopmentId\" FROM \"DevelopmentPlaces\" dp WHERE dp.\"PlaceKey\" = {Add(c.Place, NpgsqlDbType.Text)})");
            return string.Join(" AND ", clauses);
        }
    }

    private sealed class KeyCount
    {
        public string Key { get; init; } = "";
        public int Count { get; init; }
    }

    private sealed class CellRow
    {
        public string Key { get; init; } = "";
        public string Label { get; init; } = "";
        public double Latitude { get; init; }
        public double Longitude { get; init; }
    }

    private sealed class PlaceRow
    {
        public string Key { get; init; } = "";
        public string Label { get; init; } = "";
        public int Count { get; init; }
    }

    private sealed class SubjectRow
    {
        public string Row { get; init; } = "";
        public string Id { get; init; } = "";
        public string Label { get; init; } = "";
        public string Kind { get; init; } = "";
        public int Count { get; init; }
    }

    private sealed class StudiedRow
    {
        public int AllStudies { get; init; }
        public int Total { get; init; }
        public string? Id { get; init; }
        public string? Label { get; init; }
        public int? Studies { get; init; }
        public int[]? Phases { get; init; }
        public int? NoPhase { get; init; }
    }

    private sealed class FundedRow
    {
        public int Order { get; init; }
        public string? Id { get; init; }
        public string? Label { get; init; }
        public string? Place { get; init; }
        public int Total { get; init; }
        public int Awards { get; init; }
        public int NihAwards { get; init; }
        public int NihReported { get; init; }
        public decimal? NihUsd { get; init; }
        public int NsfAwards { get; init; }
        public int NsfReported { get; init; }
        public decimal? NsfUsd { get; init; }
        public DateOnly? From { get; init; }
        public DateOnly? Through { get; init; }

        public FundingAmount Nih => new(NihAwards, NihReported, NihUsd);
        public FundingAmount Nsf => new(NsfAwards, NsfReported, NsfUsd);
    }

    private sealed class ExportRow : CardRow
    {
        public string Url { get; init; } = "";
        public string FactsJson { get; init; } = "{}";
        public DateTimeOffset FirstSeenAt { get; init; }
    }

    internal class CardRow
    {
        public const string Columns =
            """
            d."Id", d."Kind", d."Title", d."EventDate", d."Publisher", left(d."Summary", 400) AS "Summary", d."Domains",
            d."StructureIds", d."PlaceCount", d."Companies", (d."Enrichment" IS NOT NULL) AS "Enriched"
            """;

        public string Id { get; init; } = "";
        public string Kind { get; init; } = "";
        public string Title { get; init; } = "";
        public DateOnly EventDate { get; init; }
        public string Publisher { get; init; } = "";
        public string Summary { get; init; } = "";
        public string[] Domains { get; init; } = [];
        public string[] StructureIds { get; init; } = [];
        public int PlaceCount { get; init; }
        public string[] Companies { get; init; } = [];
        public bool Enriched { get; init; }

        public ExploreCard ToCard() => new(Id, Enum.Parse<DevelopmentKind>(Kind), Title, EventDate, Publisher, CardSummary(Summary),
            Domains, StructureIds, PlaceCount, Companies, Enriched);
    }
}
