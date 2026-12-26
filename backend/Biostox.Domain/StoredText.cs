namespace Biostox.Domain;

/// <summary>
/// Bound text without splitting a UTF-16 surrogate pair: the one cut for column limits, prompts and messages.
/// A naive <c>text[..max]</c> can leave a lone high surrogate, which PostgreSQL refuses to store.
/// </summary>
public static class StoredText
{
    public static string Cut(string value, int max, bool ellipsis = false)
    {
        if (value.Length <= max)
            return value;
        var end = ellipsis ? max - 1 : max;
        if (end > 0 && char.IsHighSurrogate(value[end - 1]))
            end--;
        return ellipsis ? value[..end] + "…" : value[..end];
    }
}
