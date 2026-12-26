using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Explore;
using Biostox.Application.Follows;

namespace Biostox.Application.Assistant;

/// <summary>
/// The <c>assistant_step</c> JSON Schema: one flat object, because Gemini refuses <c>oneOf</c>.
/// <c>tool</c> lists the assistant's tools; <c>args</c> names every argument they take, so strict structured outputs
/// (OpenAI) can fill it, and <see cref="AssistantTools"/> passes each tool only its own. Counts and lengths are
/// enforced by the loop. Properties are declared in the order <see cref="AssistantPrompt"/> writes them (every tool's
/// argument list follows <c>args</c>' order): Gemini's constrained decoding keeps that order and never goes back.
/// </summary>
public static class AssistantStepSchema
{
    public const string Name = "assistant_step";
    public const string ToolKind = "tool";
    public const string AnswerKind = "answer";

    public static JsonElement For(IReadOnlyList<string> tools)
    {
        var text = new JsonObject { ["type"] = "string" };
        var strings = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } };
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray("kind"),
            ["properties"] = new JsonObject
            {
                ["kind"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(ToolKind, AnswerKind) },
                ["tool"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(tools.Select(t => (JsonNode)t).ToArray()) },
                ["args"] = new JsonObject
                {
                    ["type"] = "object",
                    ["additionalProperties"] = false,
                    ["properties"] = new JsonObject
                    {
                        ["id"] = text.DeepClone(),
                        ["search"] = text.DeepClone(),
                        ["subjectKind"] = text.DeepClone(),
                        ["rows"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(QueryLandscape.RowKinds.Select(k => (JsonNode)k.ToString()).ToArray()) },
                        ["rank"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Enum.GetNames<FundingSort>().Select(n => (JsonNode)n).ToArray()) },
                        ["quarter"] = text.DeepClone(),
                        ["near"] = text.DeepClone(),
                        ["within"] = new JsonObject { ["type"] = "integer" },
                        ["cell"] = text.DeepClone(),
                        ["following"] = new JsonObject { ["type"] = "boolean" },
                        ["list"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Enum.GetNames<ReadoutList>().Select(n => (JsonNode)n).ToArray()) },
                        ["days"] = new JsonObject { ["type"] = "integer" },
                        ["q"] = text.DeepClone(),
                        ["structure"] = text.DeepClone(),
                        ["domains"] = strings.DeepClone(),
                        ["kinds"] = strings.DeepClone(),
                        ["study"] = strings.DeepClone(),
                        ["company"] = text.DeepClone(),
                        ["subject"] = text.DeepClone(),
                        ["with"] = text.DeepClone(),
                        ["place"] = text.DeepClone(),
                        ["since"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("30d", "90d", "1y", "all") },
                        ["sort"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("best", "newest") },
                        ["catalog"] = text.DeepClone(),
                        ["tags"] = strings.DeepClone(),
                        ["cursor"] = text.DeepClone(),
                        ["limit"] = new JsonObject { ["type"] = "integer" }
                    }
                },
                ["answer"] = new JsonObject { ["type"] = "string", ["maxLength"] = Domain.Assistant.AssistantRun.MaxAnswerLength },
                ["citations"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["additionalProperties"] = false,
                        ["required"] = new JsonArray("id", "quote"),
                        ["properties"] = new JsonObject
                        {
                            ["id"] = text.DeepClone(),
                            ["quote"] = new JsonObject { ["type"] = "string", ["maxLength"] = Domain.Assistant.AssistantRun.MaxQuoteLength }
                        }
                    }
                }
            }
        };
        return JsonSerializer.SerializeToElement(schema);
    }
}

public sealed record StepCitation(string Id, string Quote);

/// <summary>One step as the model wrote it (after the schema check). <see cref="Args"/> holds only the non-null ones.</summary>
public sealed record AssistantStep(string Kind, string? Tool, IReadOnlyDictionary<string, JsonElement> Args, string? Answer,
    IReadOnlyList<StepCitation> Citations)
{
    public static AssistantStep FromJson(JsonElement json)
    {
        var args = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (json.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in a.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Null)
                    args[property.Name] = property.Value.Clone();
            }
        }
        var citations = new List<StepCitation>();
        if (json.TryGetProperty("citations", out var c) && c.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in c.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && Text(item, "id") is { } id && Text(item, "quote") is { } quote)
                    citations.Add(new StepCitation(id, quote));
            }
        }
        return new AssistantStep(Text(json, "kind") ?? "", Text(json, "tool"), args, Text(json, "answer"), citations);
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
