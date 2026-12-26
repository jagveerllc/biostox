using System.Globalization;
using System.Text;
using Biostox.Application.Explore;
using Biostox.Domain.Intelligence;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace Biostox.Infrastructure.Intelligence;

internal sealed class NearbyReader(IntelligenceDbContext db) : INearbyReader
{
    /// <summary>More than the farthest a place can be from the mean position of its globe cell, which is 0.1° wide.</summary>
    private const int CellKilometers = 16;

    public async Task<(int Total, IReadOnlyList<NearbyTrial> Items)> TrialsAsync(ExploreCriteria criteria, double latitude, double longitude, int within,
        int take, CancellationToken cancellationToken)
    {
        var sql = new ExploreReader.Sql();
        var (lat, lon) = (sql.Add(latitude, NpgsqlDbType.Double), sql.Add(longitude, NpgsqlDbType.Double));
        // The great-circle distance in kilometers.
        string Distance(string row) => $"""
            (12742 * asin(least(1, sqrt(power(sin(radians({row}."Latitude" - {lat}) / 2), 2)
                + cos(radians({lat})) * cos(radians({row}."Latitude")) * power(sin(radians({row}."Longitude" - {lon}) / 2), 2)))))
            """;
        var text = $"""
            WITH places AS (
                SELECT p."DevelopmentId", p."Label", {Distance("p")} AS km
                FROM "PlaceCells" c JOIN "DevelopmentPlaces" p ON p."CellKey" = c."CellKey"
                WHERE {Distance("c")} <= {sql.Add(within + CellKilometers, NpgsqlDbType.Integer)}
                    AND p."Role" = '{DevelopmentPlace.StudyLocation}' AND p."Recruiting" IS DISTINCT FROM false),
            near AS (
                SELECT "DevelopmentId", min(km) AS km, count(*)::int AS places, (array_agg("Label" ORDER BY km, "Label"))[1] AS nearest
                FROM places WHERE km <= {sql.Add(within, NpgsqlDbType.Integer)} GROUP BY "DevelopmentId")
            SELECT d."Id", d."Title", d."Url", d."FacetKeys" AS "Keys", n.nearest AS "Nearest", round(n.km)::int AS "Kilometers", n.places AS "Places",
                d."Facts"->>'sponsor' AS "Sponsor", d."Facts"->>'sex' AS "Sex", d."Facts"->>'minimumAge' AS "MinimumAge",
                d."Facts"->>'maximumAge' AS "MaximumAge", (d."Facts"->>'healthyVolunteers')::boolean AS "HealthyVolunteers",
                d."Facts"->>'lastUpdatedDate' AS "Updated", count(*) OVER ()::int AS "Total"
            FROM near n JOIN "Developments" d ON d."Id" = n."DevelopmentId"
            WHERE {sql.Where(criteria)} AND d."Facts"->>'status' = 'RECRUITING'
            ORDER BY n.km, d."EventDate" DESC, d."Id" LIMIT {sql.Add(take, NpgsqlDbType.Integer)}
            """;
        var rows = await db.Database.SqlQueryRaw<TrialRow>(text, sql.Parameters).ToListAsync(cancellationToken);
        return (rows.FirstOrDefault()?.Total ?? 0, rows.Select(r => new NearbyTrial(r.Id, r.Title, r.Sponsor, StudyFilters.PhasesOf(r.Keys), r.Sex,
            r.MinimumAge, r.MaximumAge, r.HealthyVolunteers, r.Updated, r.Url, r.Nearest, r.Kilometers, r.Places)).ToList());
    }

    public async Task<IReadOnlyList<StudyPlace>> PlacesAsync(string prefix, int take, CancellationToken cancellationToken)
    {
        var sql = new ExploreReader.Sql();
        var patterns = new[] { prefix, WithoutAccents(prefix) }.Select(p => ExploreReader.EscapeLike(p) + "%").ToArray();
        var text = $"""
            SELECT mode() WITHIN GROUP (ORDER BY "PlaceKey") AS "Key", "Label" FROM "DevelopmentPlaces"
            WHERE "Role" = '{DevelopmentPlace.StudyLocation}' AND "Label" ILIKE ANY ({sql.Add(patterns, NpgsqlDbType.Array | NpgsqlDbType.Text)})
            GROUP BY "Label" ORDER BY count(*) DESC, "Label" LIMIT {sql.Add(take, NpgsqlDbType.Integer)}
            """;
        var rows = await db.Database.SqlQueryRaw<PlaceRow>(text, sql.Parameters).ToListAsync(cancellationToken);
        return rows.Select(r => new StudyPlace(r.Key, r.Label)).ToList();
    }

    // A source may have dropped the place since it was chosen. Then its position has to do.
    public async Task<string> LabelAsync(string placeKey, CancellationToken cancellationToken) =>
        await db.DevelopmentPlaces.Where(p => p.PlaceKey == placeKey).GroupBy(p => p.Label).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
            .Select(g => g.Key).FirstOrDefaultAsync(cancellationToken) ?? placeKey;

    private static string WithoutAccents(string text) =>
        string.Concat(text.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));

    private sealed class PlaceRow
    {
        public string Key { get; init; } = "";
        public string Label { get; init; } = "";
    }

    private sealed class TrialRow
    {
        public string Id { get; init; } = "";
        public string Title { get; init; } = "";
        public string Url { get; init; } = "";
        public string[] Keys { get; init; } = [];
        public string Nearest { get; init; } = "";
        public int Kilometers { get; init; }
        public int Places { get; init; }
        public string? Sponsor { get; init; }
        public string? Sex { get; init; }
        public string? MinimumAge { get; init; }
        public string? MaximumAge { get; init; }
        public bool? HealthyVolunteers { get; init; }
        public string? Updated { get; init; }
        public int Total { get; init; }
    }
}
