using System.Buffers.Text;
using System.Globalization;
using System.Text.Json;

namespace Biostox.Application.Common;

/// <summary>
/// The opaque text of a page cursor: base64url of its kind and values. A client may send anything back, so each cursor
/// checks the values it reads.
/// </summary>
internal static class CursorText
{
    public static string Encode(string kind, params IEnumerable<object?> values) => Base64Url.EncodeToString(
        JsonSerializer.SerializeToUtf8Bytes(values.Prepend(kind).Select(v => Convert.ToString(v, CultureInfo.InvariantCulture))));

    /// <summary>The values after <paramref name="kind"/>, or none when the text isn't a cursor of that kind.</summary>
    public static string[] Decode(string cursor, string kind)
    {
        try
        {
            if (JsonSerializer.Deserialize<string[]>(Base64Url.DecodeFromChars(cursor)) is [var found, .. var values]
                && found == kind && !values.Contains(null))
                return values;
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
        }
        return [];
    }

    public static bool TryCount(string value, out int count) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out count);

    /// <summary>A time written as its UTC ticks.</summary>
    public static bool TryTime(string value, out DateTimeOffset time)
    {
        var valid = long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                    && ticks <= DateTimeOffset.MaxValue.UtcTicks;
        time = valid ? new DateTimeOffset(ticks, TimeSpan.Zero) : default;
        return valid;
    }
}
