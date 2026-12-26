using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Biostox.Application.Common;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// Reading source responses: absent or mistyped fields read as missing, never as errors. Text is cleaned
/// (<see cref="UntrustedText"/>), and a string with a lone surrogate escape reads with U+FFFD in its place.
/// </summary>
internal static class SourceJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// How many days past today a record's date may be (clock and time-zone slack). A record dated later makes no draft
    /// and moves no cursor.
    /// </summary>
    public const int MaxDaysAhead = 1;

    /// <summary>A record's draft, or null when it makes none or can't be read: one bad record never fails its page.</summary>
    public static DevelopmentDraft? Record(Func<DevelopmentDraft?> draft)
    {
        try
        {
            return draft();
        }
        catch (Exception e) when (e is not SourceFetchException)
        {
            return null;
        }
    }

    /// <summary>A record's drafts (one source record can make several), or null when it can't be read.</summary>
    public static List<DevelopmentDraft>? Records(Func<List<DevelopmentDraft>> drafts)
    {
        try
        {
            return drafts();
        }
        catch (Exception e) when (e is not SourceFetchException)
        {
            return null;
        }
    }

    /// <summary>What <paramref name="read"/> says about a record, or false when it can't be read.</summary>
    public static bool TryRead(Func<bool> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is not SourceFetchException)
        {
            return false;
        }
    }

    /// <summary>Parses a response body, or fails the fetch with <c>invalid-response</c>.</summary>
    public static JsonDocument Parse(string body, string label)
    {
        try
        {
            return JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException e)
        {
            throw new SourceFetchException("invalid-response", $"{label} answered with something other than JSON.", inner: e);
        }
    }

    public static JsonElement? Get(this JsonElement element, params string[] path)
    {
        var current = element;
        foreach (var name in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
                return null;
        }
        return current.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : current;
    }

    public static string? Text(this JsonElement element, params string[] path)
    {
        var value = element.Get(path);
        return value?.ValueKind switch
        {
            JsonValueKind.String => Clean(StringValue(value.Value)),
            JsonValueKind.Number => value.Value.GetRawText(),
            _ => null
        };
    }

    public static IEnumerable<JsonElement> Items(this JsonElement element, params string[] path) =>
        element.Get(path) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];

    public static List<string> Texts(this JsonElement element, params string[] path) =>
        element.Items(path).Select(e => e.ValueKind == JsonValueKind.String ? Clean(StringValue(e)) : null).OfType<string>().ToList();

    public static long? Number(this JsonElement element, params string[] path) => element.Get(path) switch
    {
        { ValueKind: JsonValueKind.Number } n when n.TryGetInt64(out var v) => v,
        { ValueKind: JsonValueKind.Number } n when n.TryGetDouble(out var d) && double.IsFinite(d) => (long)Math.Round(d),
        { ValueKind: JsonValueKind.String } s when long.TryParse(StringValue(s), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) => v,
        _ => null
    };

    /// <summary>A date from <c>2026-11-02</c>, <c>2026-11-02T00:00:00</c> or (NSF) <c>11/02/2026</c>.</summary>
    public static DateOnly? Date(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (text.Length >= 10 && DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso))
            return iso;
        return DateOnly.TryParseExact(text, "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var us) ? us : null;
    }

    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static void Set(JsonObject facts, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
            facts[name] = value;
    }

    public static void Set(JsonObject facts, string name, long? value)
    {
        if (value is not null)
            facts[name] = value.Value;
    }

    public static void Set(JsonObject facts, string name, IReadOnlyCollection<string> values)
    {
        if (values.Count > 0)
            facts[name] = new JsonArray(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());
    }

    /// <summary>
    /// Cleaned (<see cref="UntrustedText"/>), trimmed, with runs of whitespace (including line breaks) collapsed, or
    /// null when empty.
    /// </summary>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        text = UntrustedText.Clean(text);
        return string.IsNullOrWhiteSpace(text) ? null : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string StringValue(JsonElement element) => UntrustedText.Read(element);

    /// <summary>Python's <c>str.title()</c>, so place labels read as the bundled collection's do ("Kingston").</summary>
    public static string TitleCase(string text)
    {
        var chars = text.ToCharArray();
        var previousCased = false;
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            chars[i] = previousCased ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c);
            previousCased = char.IsLetter(c);
        }
        return new string(chars);
    }
}
