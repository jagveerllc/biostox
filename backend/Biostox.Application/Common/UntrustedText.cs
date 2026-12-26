using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Biostox.Application.Common;

/// <summary>
/// Text from outside the app, made storable: C0 control characters other than tab, line feed and carriage return
/// are removed (PostgreSQL refuses NUL in text and jsonb), the vertical tab and form feed becoming a space, and a
/// lone UTF-16 surrogate becomes U+FFFD. Clean text comes back as the same string, so cleaning never changes a
/// stored record's content hash.
/// </summary>
public static class UntrustedText
{
    public static bool IsClean(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (IsDisallowedControl(c))
                return false;
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                i++;
            else if (char.IsSurrogate(c))
                return false;
        }
        return true;
    }

    public static string Clean(string text) => IsClean(text) ? text : Rebuild(text, controls: true);

    /// <summary>
    /// A JSON string's value. <see cref="JsonElement.GetString"/> refuses a lone surrogate escape (<c>"\ud800"</c>);
    /// such a string is unescaped here instead, with U+FFFD in its place. Nothing else is changed: clean it to store it.
    /// </summary>
    public static string Read(JsonElement element)
    {
        try
        {
            return element.GetString() ?? "";
        }
        catch (InvalidOperationException) when (element.ValueKind == JsonValueKind.String)
        {
            return Rebuild(Unescape(element.GetRawText()), controls: false);
        }
    }

    private static string Rebuild(string text, bool controls)
    {
        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (controls && IsDisallowedControl(c))
            {
                if (char.IsWhiteSpace(c))
                    clean.Append(' ');
                continue;
            }
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                clean.Append(c).Append(text[++i]);
            else
                clean.Append(char.IsSurrogate(c) ? '\uFFFD' : c);
        }
        return clean.ToString();
    }

    /// <summary>The value of a raw JSON string token (quotes included), which the parser has already checked.</summary>
    private static string Unescape(string raw)
    {
        var text = new StringBuilder(raw.Length);
        for (var i = 1; i < raw.Length - 1; i++)
        {
            if (raw[i] != '\\')
            {
                text.Append(raw[i]);
                continue;
            }
            var escape = raw[++i];
            if (escape == 'u')
            {
                text.Append((char)int.Parse(raw.AsSpan(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 4;
                continue;
            }
            text.Append(escape switch { 'b' => '\b', 'f' => '\f', 'n' => '\n', 'r' => '\r', 't' => '\t', _ => escape });
        }
        return text.ToString();
    }

    private static bool IsDisallowedControl(char c) => c < ' ' && c is not ('\t' or '\n' or '\r');
}
