using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using Npgsql;
using NpgsqlTypes;

namespace Biostox.Tests.Explore;

/// <summary>
/// Writes a synthetic development store with binary COPY, for the Explore performance bar: studies,
/// awards and news spread over three years, a skewed pool of subjects (a few very common, most rare), clinical
/// studies with many sites, awards with one city, a handful of issuers. Deterministic for a given seed. Child rows
/// and the row's denormalized columns agree, as the writer keeps them.
/// </summary>
public static class ExploreDataGenerator
{
    public const string SymbolPrefix = "GEN";
    private const int Issuers = 28;
    private const int Cities = 3000;

    private static readonly string[] Words =
    [
        "CRISPR", "antibody", "lymphoma", "heart", "lung", "kidney", "liver", "brain", "mitochondria", "vaccine",
        "gene", "therapy", "cell", "protein", "enzyme", "soil", "microbiome", "fermentation", "biomaterial",
        "sequencing", "imaging", "diabetes", "obesity", "Alzheimer", "oncology", "RNA", "peptide", "bioreactor",
        "crop", "climate", "marine", "algae", "yeast", "plasmid", "receptor", "inhibitor", "diagnostic", "assay"
    ];

    private static readonly string[] Domains = BiotechTaxonomy.Domains.Select(d => d.Id).ToArray();

    public static async Task GenerateAsync(string connectionString, int count, DateTimeOffset now, int seed = 2026)
    {
        var random = new Random(seed);
        // Studies' status and dates (for Readouts) come from a generator of their own, so the rest stays as it was.
        var facts = new Random(seed + 1);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var structures = ExploreTaxonomy.Structures;
        var subjects = Enumerable.Range(0, Math.Max(1000, count / 5)).Select(i =>
        {
            var kind = (i % 5) switch { 0 or 1 => SubjectKind.Organization, 2 or 3 => SubjectKind.Intervention, _ => SubjectKind.Condition };
            var label = $"{kind} {Words[i % Words.Length]} {i}";
            return new Subject(SubjectKey.Id(kind, label), kind, label, SubjectKey.Normalize(label));
        }).ToArray();
        var cities = Enumerable.Range(0, Cities).Select(i => (Label: $"City {i}",
            Lat: Math.Round(random.NextDouble() * 120 - 55, 4), Lon: Math.Round(random.NextDouble() * 340 - 170, 4))).ToArray();

        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { CommandTimeout = 0 }.ConnectionString);
        await connection.OpenAsync();

        // Building the secondary indexes once after loading is much faster than maintaining them row by row.
        var indexes = new List<(string Name, string Definition)>();
        await using (var command = new NpgsqlCommand(
            "SELECT indexname, indexdef FROM pg_indexes WHERE schemaname = 'public' AND indexname NOT LIKE 'PK_%' AND tablename IN " +
            "('Developments','DevelopmentStructures','DevelopmentSubjects','DevelopmentPlaces','DevelopmentIssuers','Subjects')", connection))
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                indexes.Add((reader.GetString(0), reader.GetString(1)));
        foreach (var (name, _) in indexes)
            await ExecuteAsync(connection, $"DROP INDEX \"{name}\"");
        try
        {
            // The rows are consistent by construction; skipping the foreign-key triggers saves millions of lookups.
            await ExecuteAsync(connection, "SET session_replication_role = replica");
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
        }

        await using (var command = new NpgsqlCommand(string.Join(";",
            Enumerable.Range(0, Issuers).Select(i =>
                $"INSERT INTO \"Issuers\" (\"Symbol\",\"Exchange\",\"Name\",\"IdentitySourceUrl\",\"Aliases\") VALUES ('{SymbolPrefix}{i:00}','NASDAQ','Generated Issuer {i}','https://example.org/issuers','{{\"Generated Issuer {i}\"}}') ON CONFLICT DO NOTHING")), connection))
            await command.ExecuteNonQueryAsync();

        await using (var writer = await connection.BeginBinaryImportAsync(
            "COPY \"Subjects\" (\"Id\",\"Kind\",\"Label\",\"NormalizedLabel\") FROM STDIN (FORMAT BINARY)"))
        {
            foreach (var s in subjects)
            {
                await writer.StartRowAsync();
                await writer.WriteAsync(s.Id);
                await writer.WriteAsync(s.Kind.ToString());
                await writer.WriteAsync(s.Label);
                await writer.WriteAsync(s.NormalizedLabel);
            }
            await writer.CompleteAsync();
        }

        var links = new List<(string Dev, string Subject, string Relation)>();
        var places = new List<(string Dev, int Ordinal, string Label, double Lat, double Lon, string Role, string Precision)>();
        var associations = new List<(string Dev, string Structure)>();
        var issuers = new List<(string Dev, string Symbol)>();

        await using (var writer = await connection.BeginBinaryImportAsync(
            "COPY \"Developments\" (\"Id\",\"Kind\",\"Title\",\"Summary\",\"Url\",\"Publisher\",\"SourceKey\",\"NativeId\",\"EventDate\"," +
            "\"FirstSeenAt\",\"ChangedAt\",\"ContentHash\",\"Facts\",\"Domains\",\"EvidenceText\",\"EvidenceKind\",\"EvidenceLocator\"," +
            "\"License\",\"ClassificationRevision\",\"Enrichment\",\"StructureIds\",\"Companies\",\"PlaceCount\",\"CellKeys\",\"FacetKeys\",\"SubjectText\") " +
            "FROM STDIN (FORMAT BINARY)"))
        {
            for (var n = 0; n < count; n++)
            {
                var roll = random.NextDouble();
                var (kind, source, prefix, publisher) = roll switch
                {
                    < 0.35 => (DevelopmentKind.ClinicalStudy, "ctgov", "ctg-gen", "ClinicalTrials.gov"),
                    < 0.65 => (DevelopmentKind.ResearchAward, "nih", "nih-gen", "NIH RePORTER"),
                    < 0.85 => (DevelopmentKind.ResearchAward, "nsf", "nsf-gen", "NSF Awards"),
                    _ => (DevelopmentKind.News, "feed:generated", "news-gen", "Generated feed")
                };
                var id = $"{prefix}{n:0000000}";
                var title = string.Join(' ', Enumerable.Range(0, 8).Select(_ => Words[random.Next(Words.Length)])) + $" study {n}";
                var summary = $"Generated record {n}. " + string.Join(' ', Enumerable.Range(0, 25).Select(_ => Words[random.Next(Words.Length)])) + ".";
                var domains = Enumerable.Range(0, 1 + random.Next(2))
                    .Select(_ => random.NextDouble() < 0.5 ? "biopharma" : Domains[random.Next(Domains.Length)]).Distinct().Order().ToArray();
                var picked = random.NextDouble() < 0.4
                    ? Enumerable.Range(0, 1 + random.Next(3)).Select(_ => structures[random.Next(structures.Count)]).DistinctBy(s => s.Id).ToArray()
                    : [];
                foreach (var s in picked) associations.Add((id, s.Id));
                var symbols = random.NextDouble() < 0.12 ? new[] { $"{SymbolPrefix}{random.Next(Issuers):00}" } : [];
                foreach (var s in symbols) issuers.Add((id, s));
                var subjectCount = 2 + random.Next(5);
                var labels = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (var k = 0; k < subjectCount; k++)
                {
                    var subject = subjects[(int)(subjects.Length * Math.Pow(random.NextDouble(), 2.5))];
                    if (!seen.Add(subject.Id)) continue;
                    links.Add((id, subject.Id, subject.Kind == SubjectKind.Organization ? "Lead sponsor" : subject.Kind.ToString()));
                    labels.Add(subject.Label);
                }
                var placeCount = kind switch
                {
                    DevelopmentKind.ClinicalStudy => random.NextDouble() < 0.7 ? Math.Min(200, 1 + (int)(-Math.Log(1 - random.NextDouble()) * 5)) : 0,
                    DevelopmentKind.ResearchAward => random.NextDouble() < 0.85 ? 1 : 0,
                    _ => random.NextDouble() < 0.05 ? 1 : 0
                };
                var cells = new SortedSet<string>(StringComparer.Ordinal);
                for (var p = 0; p < placeCount; p++)
                {
                    var city = cities[(int)(Cities * Math.Pow(random.NextDouble(), 1.8))];
                    var exact = kind == DevelopmentKind.ClinicalStudy && random.NextDouble() < 0.5;
                    var lat = exact ? city.Lat + random.Next(-50, 50) / 10000.0 : city.Lat;
                    var lon = exact ? city.Lon + random.Next(-50, 50) / 10000.0 : city.Lon;
                    places.Add((id, p, city.Label, lat, lon, kind == DevelopmentKind.ClinicalStudy ? DevelopmentPlace.StudyLocation : "Awardee", exact ? "exact" : "city"));
                    cells.Add(DevelopmentPlace.KeyFor(lat, lon, 1));
                }
                var structureIds = picked.Select(s => s.Id).Order(StringComparer.Ordinal).ToArray();
                var facets = new List<string> { Development.NetworkFacet, Development.KindFacet + kind };
                if (placeCount > 0) facets.Add(Development.GlobeFacet);
                if (symbols.Length > 0) facets.Add(Development.MarketsFacet);
                facets.AddRange(picked.Select(s => Development.LensFacet + s.Lens).Distinct());
                facets.AddRange(structureIds.Select(x => Development.StructureFacet + x));
                facets.AddRange(symbols.Select(x => Development.CompanyFacet + x));
                facets.AddRange(domains.Select(x => Development.DomainFacet + x));
                var recordFacts = kind == DevelopmentKind.ClinicalStudy ? StudyFacts(n, facts, today) : $"{{\"amount\":{n}}}";
                if (kind == DevelopmentKind.ClinicalStudy)
                    facets.AddRange(StudyFilters.Of(JsonNode.Parse(recordFacts)!.AsObject()).Select(x => Development.StudyFacet + x));

                await writer.StartRowAsync();
                await writer.WriteAsync(id);
                await writer.WriteAsync(kind.ToString());
                await writer.WriteAsync(title);
                await writer.WriteAsync(summary);
                await writer.WriteAsync($"https://example.org/{id}");
                await writer.WriteAsync(publisher);
                await writer.WriteAsync(source);
                await writer.WriteAsync(id);
                await writer.WriteAsync(today.AddDays(-random.Next(1095)), NpgsqlDbType.Date);
                await writer.WriteAsync(now.AddMinutes(-random.Next(1_000_000)), NpgsqlDbType.TimestampTz);
                await writer.WriteAsync(now, NpgsqlDbType.TimestampTz);
                await writer.WriteAsync(new string('0', 64));
                await writer.WriteAsync(recordFacts, NpgsqlDbType.Jsonb);
                await writer.WriteAsync(domains, NpgsqlDbType.Array | NpgsqlDbType.Text);
                await writer.WriteAsync(summary);
                await writer.WriteAsync("EditorialSummary");
                await writer.WriteAsync("generated");
                await writer.WriteAsync("Generated test data. Selected factual identifiers, titles and dates only; no source content is republished.");
                await writer.WriteAsync(ExploreTaxonomy.ClassificationRevision);
                await writer.WriteNullAsync();
                await writer.WriteAsync(structureIds, NpgsqlDbType.Array | NpgsqlDbType.Text);
                await writer.WriteAsync(symbols, NpgsqlDbType.Array | NpgsqlDbType.Text);
                await writer.WriteAsync(placeCount);
                await writer.WriteAsync(cells.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
                await writer.WriteAsync(facets.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
                await writer.WriteAsync(string.Join(' ', labels.Concat(symbols)));
            }
            await writer.CompleteAsync();
        }

        await CopyAsync(connection, "COPY \"DevelopmentSubjects\" (\"DevelopmentId\",\"NameId\",\"SubjectId\",\"Relation\") FROM STDIN (FORMAT BINARY)",
            links, async (w, l) => { await w.WriteAsync(l.Dev); await w.WriteAsync(l.Subject); await w.WriteAsync(l.Subject); await w.WriteAsync(l.Relation); });
        await CopyAsync(connection, "COPY \"DevelopmentStructures\" (\"DevelopmentId\",\"StructureId\",\"Basis\",\"Role\",\"Context\",\"Explanation\",\"Locator\",\"MatchedText\") FROM STDIN (FORMAT BINARY)",
            associations, async (w, a) =>
            {
                await w.WriteAsync(a.Dev); await w.WriteAsync(a.Structure); await w.WriteAsync(AssociationBasis.Rule);
                await w.WriteAsync("Research topic"); await w.WriteAsync("Generated"); await w.WriteAsync("Generated association.");
                await w.WriteAsync("title"); await w.WriteAsync(a.Structure);
            });
        await CopyAsync(connection, "COPY \"DevelopmentPlaces\" (\"DevelopmentId\",\"Ordinal\",\"Label\",\"Latitude\",\"Longitude\",\"Role\",\"Context\",\"Locator\",\"Precision\",\"PlaceKey\",\"CellKey\") FROM STDIN (FORMAT BINARY)",
            places, async (w, p) =>
            {
                await w.WriteAsync(p.Dev); await w.WriteAsync(p.Ordinal); await w.WriteAsync(p.Label);
                await w.WriteAsync(p.Lat); await w.WriteAsync(p.Lon); await w.WriteAsync(p.Role);
                await w.WriteAsync("Generated"); await w.WriteAsync("generated"); await w.WriteAsync(p.Precision);
                await w.WriteAsync(DevelopmentPlace.KeyFor(p.Lat, p.Lon, 4)); await w.WriteAsync(DevelopmentPlace.KeyFor(p.Lat, p.Lon, 1));
            });
        await CopyAsync(connection, "COPY \"DevelopmentIssuers\" (\"DevelopmentId\",\"Symbol\",\"Role\",\"SourceUrl\",\"Locator\",\"Basis\") FROM STDIN (FORMAT BINARY)",
            issuers, async (w, i) =>
            {
                await w.WriteAsync(i.Dev); await w.WriteAsync(i.Symbol); await w.WriteAsync("Lead sponsor");
                await w.WriteAsync("https://example.org/"); await w.WriteAsync("generated"); await w.WriteAsync(IssuerBasis.Alias);
            });

        await ExecuteAsync(connection, "RESET session_replication_role");
        await ExecuteAsync(connection,
            """
            INSERT INTO "PlaceCells" ("CellKey", "Label", "Latitude", "Longitude", "Places")
            SELECT "CellKey", mode() WITHIN GROUP (ORDER BY "Label"), avg("Latitude"), avg("Longitude"), count(*)::int
            FROM "DevelopmentPlaces" GROUP BY "CellKey"
            """);
        foreach (var (_, definition) in indexes)
            await ExecuteAsync(connection, definition);
        await ExecuteAsync(connection, "VACUUM ANALYZE");
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 0 };
        await command.ExecuteNonQueryAsync();
    }

    private static async Task CopyAsync<T>(NpgsqlConnection connection, string copy, IEnumerable<T> rows, Func<NpgsqlBinaryImporter, T, Task> write)
    {
        await using var writer = await connection.BeginBinaryImportAsync(copy);
        foreach (var row in rows)
        {
            await writer.StartRowAsync();
            await write(writer, row);
        }
        await writer.CompleteAsync();
    }

    private static readonly string[] StudyStatuses =
        ["RECRUITING", "NOT_YET_RECRUITING", "ACTIVE_NOT_RECRUITING", "ENROLLING_BY_INVITATION", "COMPLETED", "TERMINATED", "WITHDRAWN", "UNKNOWN"];

    /// <summary>A study's status and primary completion date (two years back to three ahead; one in five month-only).</summary>
    private static string StudyFacts(int n, Random random, DateOnly today)
    {
        var status = StudyStatuses[random.Next(StudyStatuses.Length)];
        var due = today.AddDays(random.Next(-730, 1096));
        var date = due.ToString(random.NextDouble() < 0.2 ? "yyyy-MM" : "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var type = due > today ? "ESTIMATED" : "ACTUAL";
        return $$"""{"generated":{{n}},"status":"{{status}}","primaryCompletionDate":"{{date}}","primaryCompletionDateType":"{{type}}"}""";
    }
}
