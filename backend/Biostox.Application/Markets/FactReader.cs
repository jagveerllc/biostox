using System.Text.Json;

namespace Biostox.Application.Markets;

/// <summary>Reads texts from a stored record's facts, each at most <see cref="MaxTextLength"/> long.</summary>
internal static class FactReader
{
    public const int MaxTextLength = 200;

    /// <summary>The facts, or nothing to read from when they are no JSON object.</summary>
    public static JsonElement Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : default;
        }
        catch (JsonException)
        {
            return default;
        }
    }

    public static string? String(JsonElement facts, string name) =>
        facts.ValueKind == JsonValueKind.Object && facts.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? Clip(value.GetString())
            : null;

    public static List<string> Strings(JsonElement facts, string name, int max)
    {
        if (facts.ValueKind != JsonValueKind.Object || !facts.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
            return [];
        return value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => Clip(v.GetString()))
            .OfType<string>().Distinct(StringComparer.Ordinal).Take(max).ToList();
    }

    private static string? Clip(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        text = text.Trim();
        return text.Length <= MaxTextLength ? text : text[..(MaxTextLength - 1)] + "…";
    }
}
