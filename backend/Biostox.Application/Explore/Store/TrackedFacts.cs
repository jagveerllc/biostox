using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore.Store;

/// <summary>A tracked fact whose value changed: its name and its values as text (null when absent).</summary>
public sealed record FactChange(string Field, string? Before, string? After);

/// <summary>
/// The facts whose changes the store records, per record kind: what someone watching a study, an award or a preprint
/// wants to hear about. A change is recorded when a fact the stored content already had takes another value, or,
/// for the facts in <see cref="Appearing"/>, when it first appears (a preprint's published version). A fact that a
/// newer version of an adapter starts to read is not a change, so adding one never floods New.
/// </summary>
public static class TrackedFacts
{
    public static IReadOnlyList<string> For(DevelopmentKind kind) => kind switch
    {
        DevelopmentKind.ClinicalStudy =>
        [
            DevelopmentFacts.Status, DevelopmentFacts.Phases, DevelopmentFacts.Enrollment, DevelopmentFacts.PrimaryCompletionDate,
            DevelopmentFacts.CompletionDate, DevelopmentFacts.HasResults
        ],
        DevelopmentKind.ResearchAward => [DevelopmentFacts.Amount, DevelopmentFacts.EndDate],
        DevelopmentKind.FdaDate => [DevelopmentFacts.DueDate, DevelopmentFacts.Status],
        DevelopmentKind.Preprint => [DevelopmentFacts.Version, DevelopmentFacts.PublishedDoi],
        _ => []
    };

    /// <summary>Facts whose first appearance is itself the news.</summary>
    public static IReadOnlySet<string> Appearing { get; } = new HashSet<string>([DevelopmentFacts.PublishedDoi], StringComparer.Ordinal);

    /// <summary>The tracked facts of <paramref name="kind"/> that differ between the stored facts and the new ones.</summary>
    public static IReadOnlyList<FactChange> Diff(DevelopmentKind kind, string storedFacts, JsonObject facts)
    {
        var tracked = For(kind);
        if (tracked.Count == 0)
            return [];
        JsonObject? stored;
        try
        {
            stored = JsonNode.Parse(storedFacts) as JsonObject;
        }
        catch (JsonException)
        {
            return [];
        }
        if (stored is null)
            return [];

        var changes = new List<FactChange>();
        foreach (var field in tracked)
        {
            var had = stored.TryGetPropertyValue(field, out var before) && before is not null;
            var has = facts.TryGetPropertyValue(field, out var after) && after is not null;
            if (!had && !(has && Appearing.Contains(field)))
                continue;
            if (had && !has)
                continue;
            var (from, to) = (Text(before), Text(after));
            if (from != to)
                changes.Add(new FactChange(field, from, to));
        }
        return changes;
    }

    /// <summary>A fact's value as text: strings as they are, numbers as JSON writes them, lists joined with ", ".</summary>
    public static string? Text(JsonNode? node) => node switch
    {
        null => null,
        JsonArray array => string.Join(", ", array.Select(Text).OfType<string>()),
        JsonValue value when value.TryGetValue<string>(out var s) => s,
        JsonValue value when value.TryGetValue<bool>(out var b) => b ? "true" : "false",
        // Numbers as JSON writes them, the same whether the node was parsed or built.
        _ => node.ToJsonString()
    };
}
