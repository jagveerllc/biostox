using System.Text.RegularExpressions;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// What an FDA label says a drug is for, as lines to read. openFDA gives the section as one run of text: the full
/// wording, the summary that opens a label since 2006 ("ORGOVYX is a gonadotropin-releasing hormone (GnRH) receptor
/// antagonist indicated for …", each part closed by its section's number) and the subsections, which say it again in full.
/// The summary is what a reader wants, with the limits of use; an older label has only the full wording.
/// </summary>
internal static partial class LabelText
{
    private const int MaxRead = 40_000;
    private const int MaxLength = 12_000;
    private const string Class = @"[^.]{0,80}?(?:\s(?:is|are)|,)\s(?:an?|the)\s[^.]{3,200}?\bindicated\b";

    public static IReadOnlyList<string> Indications(string text)
    {
        if (text.Length > MaxRead)
            text = text[..MaxRead];
        var numbered = NumberedHeading().IsMatch(text);
        text = Heading().Replace(text, "");
        if (numbered)
            text = SectionNumber().Replace(Summary(text), "\n");
        text = Reference().Replace(text, "");
        text = Limits().Replace(Bullet().Replace(text, "\n"), "\n");

        var lines = new List<string>();
        var length = 0;
        foreach (var line in text.Split('\n').Select(l => SpaceBefore().Replace(l, "$1").TrimStart(' ', '.', ',', ';', ':', '-', '–').TrimEnd()).Where(l => l.Length > 2))
        {
            if (length + line.Length > MaxLength)
            {
                lines.Add("…");
                break;
            }
            lines.Add(line);
            length += line.Length;
        }
        // "X is a … indicated for the treatment of:" introduces the list, and its first item is a line like the others.
        if (lines.Count > 1 && Introduction().Match(lines[0]) is { Success: true } introduction)
        {
            lines.Insert(1, lines[0][introduction.Length..]);
            lines[0] = introduction.Value.TrimEnd();
        }
        return lines;
    }

    /// <summary>The label's summary, without the full wording before it and the subsections after it. The whole text when it can't be told apart.</summary>
    private static string Summary(string text)
    {
        if (Subsection().Match(text) is { Success: true, Index: > 60 } subsection)
            text = text[..subsection.Index];
        var last = SectionNumber().Matches(text).LastOrDefault();
        if (last is null)
            return text;
        var start = 0;
        if (Name().Match(text) is { Success: true } name
            && Regex.Match(text, $@"(?<!\S){Regex.Escape(name.Value)}\b{Class}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))
                is { Success: true } summary
            && text[..summary.Index].Contains("indicated", StringComparison.OrdinalIgnoreCase))
            start = summary.Index;
        // The full wording of the limits can follow the summary's own.
        var end = last.Index + last.Length;
        var repeats = start < end && Limits().IsMatch(text[start..end]) && Limits().Match(" " + text[end..].TrimStart()) is { Success: true, Index: 0 };
        return repeats ? text[start..end] : text[start..];
    }

    [GeneratedRegex(@"^1\s?\.?\s?INDICATION", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NumberedHeading();

    [GeneratedRegex(@"^(?:1\s?\.?\s?)?(?:INDICATIONS?\s?(?:AND|&|/)\s?USAGE|INDICATIONS?|USES?)\b\s?[:.]?\s?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Heading();

    /// <summary>The first subsection's heading: "1.1 Multiple Myeloma", not a mention of it in brackets.</summary>
    [GeneratedRegex(@"(?<![(\[,.\d])\s1\.1\.?\s(?=\p{Lu})", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Subsection();

    /// <summary>"( 1.1 )" or "(1, 2.1)", which closes each part of the summary.</summary>
    [GeneratedRegex(@"\s?[(\[]\s?1(?:\.\d+)?(?:\s?(?:,|and|to|-|–)\s?\d+(?:\.\d+)*)*\s?[)\]]\s?[.,;]?", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SectionNumber();

    /// <summary>"[see Clinical Studies (14.1)]", "(see WARNINGS)" and other sections' numbers.</summary>
    [GeneratedRegex(@"\s?\[\s?see\b[^\]]*\]|\s?\(\s?see\b[^()]*(?:\([^()]*\)[^()]*)*\)|\s?[(\[]\s?\d+\.\d+(?:\s?(?:,|and|to|-|–)\s?\d+(?:\.\d+)*)*\s?[)\]]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Reference();

    [GeneratedRegex(@"\s?[•●▪◦∘]\s?", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Bullet();

    [GeneratedRegex(@"\s(?=(?:Important )?Limitations? of Use\b)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Limits();

    [GeneratedRegex(@"^.*?\bindicated\b[^:.]*:\s*(?=\S)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Introduction();

    [GeneratedRegex(@"\s+([.,;:])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SpaceBefore();

    [GeneratedRegex(@"^[\w'-]{4,}", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Name();
}
