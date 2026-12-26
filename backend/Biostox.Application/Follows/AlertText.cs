using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Follows;

/// <summary>
/// Words for feeds and emails, as the app shows them: record kinds, the names of tracked facts and their values
/// (<c>NOT_YET_RECRUITING</c> → "Not yet recruiting", <c>2027-03-31</c> → "Mar 31, 2027", amounts in U.S. dollars).
/// Mirrors the SPA's <c>development-text.ts</c> for the facts the change history tracks. Everything returned is plain
/// text, cleaned of characters XML can't carry; callers escape it for where it goes.
/// </summary>
public static partial class AlertText
{
    public static string KindLabel(DevelopmentKind kind) => kind switch
    {
        DevelopmentKind.ClinicalStudy => "Clinical study",
        DevelopmentKind.ResearchAward => "Research award",
        DevelopmentKind.Approval => "Approval",
        DevelopmentKind.Preprint => "Preprint",
        DevelopmentKind.Filing => "SEC filing",
        DevelopmentKind.FdaDate => "FDA date",
        DevelopmentKind.News => "News",
        DevelopmentKind.Announcement => "Announcement",
        _ => "Development"
    };

    private static readonly Dictionary<string, string> FactLabels = new(StringComparer.Ordinal)
    {
        ["phases"] = "Phase",
        ["status"] = "Status",
        ["enrollment"] = "Enrollment",
        ["primaryCompletionDate"] = "Primary completion",
        ["completionDate"] = "Completion",
        ["hasResults"] = "Results posted",
        ["resultsFirstPostedDate"] = "Results first posted",
        ["amount"] = "Amount",
        ["endDate"] = "End date",
        ["version"] = "Version",
        ["publishedDoi"] = "Journal DOI",
        ["approvalDate"] = "Approved",
        ["dueDate"] = "FDA date",
        ["reviewPriority"] = "Review priority"
    };

    /// <summary>Facts whose values are registry codes, shown as words; others stay as given.</summary>
    private static readonly HashSet<string> Coded = new(StringComparer.Ordinal)
    {
        "phases", "status", "studyType", "sponsorClass", "interventionTypes", "reviewPriority", "designations"
    };

    /// <summary>A fact's name as the record page shows it; others named from their keys (<c>lastUpdatedDate</c> → "Last updated date").</summary>
    public static string FactLabel(string field)
    {
        if (FactLabels.TryGetValue(field, out var label))
            return label;
        var words = CamelBoundary().Replace(field, "$1 $2").Replace('_', ' ').Replace('-', ' ').Trim().ToLowerInvariant();
        return words.Length == 0 ? field : char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>A changed fact's value as the record page shows it; "none" when it was absent.</summary>
    public static string ChangeValue(string field, string? value)
    {
        if (value is null || string.IsNullOrWhiteSpace(value))
            return "none";
        var text = Clean(value.Trim());
        if (field == "hasResults" && text is "true" or "false")
            return text == "true" ? "Yes" : "No";
        if (Coded.Contains(field))
            return string.Join(", ", text.Split(", ").Select(Code));
        if (Dated(field) && FormatDay(text) is { } day)
            return day;
        if (decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            return field == "amount"
                ? number.ToString("C0", CultureInfo.GetCultureInfo("en-US"))
                : field == "fiscalYear" ? text : number.ToString("#,0.##", CultureInfo.InvariantCulture);
        return OneLine(text, 200);
    }

    /// <summary>One line of at most <paramref name="max"/> characters (whitespace runs as one space, "…" when cut).</summary>
    public static string OneLine(string? text, int max)
    {
        var line = Whitespace().Replace(Clean(text ?? ""), " ").Trim();
        if (line.Length <= max)
            return line;
        var cut = line[..(max - 1)];
        // Never end on half of a surrogate pair.
        if (char.IsHighSurrogate(cut[^1]))
            cut = cut[..^1];
        return cut.TrimEnd() + "…";
    }

    /// <summary>
    /// Text without the characters XML 1.0 can't carry (control characters other than tab and line breaks, lone
    /// surrogates, U+FFFE and U+FFFF). Stored text is already cleaned (<c>UntrustedText</c>); this is the last guard.
    /// </summary>
    public static string Clean(string text)
    {
        StringBuilder? builder = null;
        for (var i = 0; i < text.Length; i++)
        {
            if (IsXmlChar(text, i, out var width))
                builder?.Append(text, i, width);
            else
                builder ??= new StringBuilder(text.Length).Append(text, 0, i);
            i += width - 1;
        }
        return builder?.ToString() ?? text;
    }

    private static bool IsXmlChar(string text, int i, out int width)
    {
        var c = text[i];
        width = 1;
        if (char.IsHighSurrogate(c))
        {
            if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                width = 2;
                return true;
            }
            return false;
        }
        if (char.IsLowSurrogate(c))
            return false;
        return c is '\t' or '\n' or '\r' || (c >= 0x20 && c <= 0xD7FF) || (c >= 0xE000 && c <= 0xFFFD);
    }

    private static bool Dated(string field) => field.EndsWith("Date", StringComparison.Ordinal) || field.EndsWith("At", StringComparison.Ordinal);

    /// <summary><c>2027-03-31</c> → "Mar 31, 2027"; <c>2027-03</c> → "Mar 2027"; anything else null.</summary>
    private static string? FormatDay(string text)
    {
        var en = CultureInfo.GetCultureInfo("en-US");
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return day.ToString("MMM d, yyyy", en);
        if (DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
            return month.ToString("MMM yyyy", en);
        return null;
    }

    /// <summary><c>PHASE2</c> → "Phase 2", <c>NOT_YET_RECRUITING</c> → "Not yet recruiting", <c>NA</c> → "Not applicable".</summary>
    private static string Code(string text)
    {
        if (text.Length < 2 || !CodePattern().IsMatch(text))
            return text;
        if (text == "NA")
            return "Not applicable";
        var words = PhaseNumber().Replace(text, "PHASE $1").Replace('_', ' ').ToLowerInvariant();
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    [GeneratedRegex(@"([a-z0-9])([A-Z])")]
    private static partial Regex CamelBoundary();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^[A-Z][A-Z0-9_]*$")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"PHASE(\d)")]
    private static partial Regex PhaseNumber();
}
