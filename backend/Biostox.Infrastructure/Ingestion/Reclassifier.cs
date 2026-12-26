using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// Brings stored rule links up to the classifier's revision, a batch at a time: developments from the
/// sources (not the bundled curated records) whose <c>ClassificationRevision</c> is older are classified again from
/// their stored title and facts. Curated and AI links stay. Bundled studies were stored without their intervention
/// types, so those are read from the bundled extraction.
/// </summary>
public sealed class Reclassifier(IntelligenceDbContext db, IDevelopmentWriter writer, IClassifier classifier, SeedCollection seed)
{
    /// <summary>
    /// Reclassifies up to <paramref name="batchSize"/> developments; returns how many. The writer leaves alone any
    /// that another worker rewrote in the meantime.
    /// </summary>
    public async Task<int> RunBatchAsync(int batchSize, CancellationToken cancellationToken)
    {
        var revision = classifier.Revision;
        var rows = await db.Developments.AsNoTracking()
            .Where(d => d.ClassificationRevision < revision && d.SourceKey != ExploreSources.Curated)
            .OrderBy(d => d.Id).Take(batchSize)
            .Select(d => new { d.Id, d.SourceKey, d.Kind, d.NativeId, d.Title, d.Facts, d.ContentHash })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
            return 0;

        var reclassifications = rows.Select(row =>
        {
            var facts = JsonNode.Parse(row.Facts) as JsonObject ?? new JsonObject();
            if (row.SourceKey == ExploreSources.ClinicalTrials && facts[IngestionFacts.InterventionTypes] is null && BundledInterventionTypes(row.Id) is { Count: > 0 } types)
                facts[IngestionFacts.InterventionTypes] = new JsonArray(types.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());
            var input = ClassificationInput.From(row.SourceKey, row.Kind, row.NativeId, row.Title, facts);
            return new DevelopmentReclassification(row.Id, classifier.Classify(input).Classification, revision, row.ContentHash);
        }).ToList();
        db.ChangeTracker.Clear();
        return await writer.ReclassifyAsync(reclassifications, cancellationToken);
    }

    private List<string>? BundledInterventionTypes(string id)
    {
        var item = seed.Items.FirstOrDefault(i => i.Id == id);
        if (item is null || seed.SnapshotFacts(item)?["interventions"] is not JsonArray interventions)
            return null;
        return interventions.Select(i => i?["type"] is JsonValue type && type.TryGetValue<string>(out var text) ? text : null)
            .OfType<string>().Distinct().ToList();
    }
}
