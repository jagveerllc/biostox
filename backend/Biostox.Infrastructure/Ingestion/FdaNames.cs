using System.Text;
using System.Text.RegularExpressions;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// openFDA's product names as FDA's own announcements write them in a title ("Onswik (insulin efsitora alfa-gobe)"):
/// openFDA spells most names in capitals. Only a name with no lower-case letter is changed; anything the source
/// already wrote in mixed case is kept. Facts keep the source's spelling.
/// </summary>
public static partial class FdaNames
{
    /// <summary>Release, delivery and strength suffixes that stay in capitals in a brand name ("Advair HFA", "Xyz XR").</summary>
    private static readonly HashSet<string> BrandAbbreviations = new(StringComparer.Ordinal)
    {
        "CD", "CR", "DR", "DS", "EC", "ER", "ES", "HCT", "HFA", "HP", "IR", "LA", "LR", "MR", "ODT", "RT", "SL", "SR", "XL", "XR", "XT"
    };

    /// <summary>A brand or trade name: each word with a capital first letter, abbreviations and roman numerals kept.</summary>
    public static string Brand(string name) => IsCapitals(name) ? Recase(name, BrandPart) : name;

    /// <summary>
    /// A generic (nonproprietary) name in lower case, except single letters ("hepatitis B", "N-acetyl"), roman
    /// numerals ("factor VIIa") and parts with digits ("I-131"), which keep the source's spelling.
    /// </summary>
    public static string Generic(string name) => IsCapitals(name) ? Recase(name, GenericPart) : name;

    /// <summary><paramref name="name"/> with its first letter in capitals, for a generic name that starts a title.</summary>
    public static string Leading(string name) =>
        name.Length == 0 || !char.IsLower(name[0]) ? name : char.ToUpperInvariant(name[0]) + name[1..];

    private static bool IsCapitals(string text) => text.Any(char.IsLetter) && !text.Any(char.IsLower);

    private static string BrandPart(string part)
    {
        if (part.Any(char.IsDigit) || BrandAbbreviations.Contains(part) || RomanNumeral().IsMatch(part))
            return part;
        return char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant();
    }

    private static string GenericPart(string part)
    {
        if (part.Any(char.IsDigit) || (part.Length == 1 && char.IsLetter(part[0])))
            return part;
        if (RomanNumeral().IsMatch(part))
            return part.EndsWith('A') && part.Length > 1 ? part[..^1] + "a" : part;
        return part.ToLowerInvariant();
    }

    /// <summary>
    /// Applies <paramref name="recase"/> to each run of letters and digits (an apostrophe inside a word belongs to it:
    /// "Mom's"); separators stay as they are.
    /// </summary>
    private static string Recase(string text, Func<string, string> recase)
    {
        var result = new StringBuilder(text.Length);
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var inPart = i < text.Length && (char.IsLetterOrDigit(text[i]) || (start >= 0 && text[i] is '\'' or '’'));
            if (inPart && start < 0)
                start = i;
            else if (!inPart && start >= 0)
            {
                result.Append(recase(text[start..i]));
                start = -1;
            }
            if (!inPart && i < text.Length)
                result.Append(text[i]);
        }
        return result.ToString();
    }

    /// <summary>II to XIII, optionally with a trailing A ("VIIA" is factor VIIa); a lone I, V or X is a letter.</summary>
    [GeneratedRegex("^(?:II|III|IV|VI|VII|VIII|IX|XI|XII|XIII)A?$", RegexOptions.CultureInvariant)]
    private static partial Regex RomanNumeral();
}
