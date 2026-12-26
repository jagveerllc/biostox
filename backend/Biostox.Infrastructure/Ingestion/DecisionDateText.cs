using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Biostox.Domain;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// The dates by which the FDA is to decide on an application, as a company states them in a filing: fixed rules, no
/// model. A sentence counts when it names the user fee programs' target date (PDUFA for drugs, BsUFA for biosimilars) and
/// gives a whole date that is still ahead when the company files. "The first quarter of 2027" is no date.
/// </summary>
public static partial class DecisionDateText
{
    public const int MaxQuoteLength = 500;

    /// <summary>A review takes at most a year or so; a later date is a mistake or something else.</summary>
    public const int MaxYearsAhead = 2;

    /// <summary>How far, in characters, the date may be from the words that name it.</summary>
    private const int Reach = 140;

    /// <summary>
    /// A target date, the drug when the sentence names exactly one of the company's, and the sentence. When it says that
    /// the FDA moved the date, <paramref name="Moved"/>, and the date from before if it is there; when it says that the
    /// FDA has already approved the product, <paramref name="Decided"/>.
    /// </summary>
    public sealed record Mention(DateOnly Date, string? Drug, string Quote, bool Moved = false, DateOnly? Before = null, bool Decided = false);

    /// <summary>What an HTML document says, a paragraph, list item or table cell a line. Markup inside a line leaves no gap.</summary>
    public static string Plain(string html)
    {
        var text = Hidden().Replace(html, " ");
        text = Spaces().Replace(text, " ");
        text = Blocks().Replace(text, "\n");
        text = WebUtility.HtmlDecode(Tags().Replace(text, ""));
        return string.Join('\n', text.Split('\n').Select(SourceJson.Clean).OfType<string>());
    }

    /// <summary>
    /// The target dates in <paramref name="text"/> from <paramref name="filed"/> on, each once for every drug it is
    /// given for. <paramref name="drugs"/> are the names that count as a drug, each with the name to show for it.
    /// </summary>
    public static IReadOnlyList<Mention> Find(string text, DateOnly filed, IReadOnlyDictionary<string, string> drugs)
    {
        var found = new List<Mention>();
        foreach (var sentence in text.Split('\n').SelectMany(Sentences))
        {
            if (!Target().IsMatch(sentence))
                continue;
            var (dates, before) = Dates(sentence, filed);
            if (dates.Count == 0)
                continue;
            var named = Named(sentence, drugs);
            // Two drugs and one date, or the other way round: the sentence itself says which is which.
            var drug = named.Count == 1 ? named[0] : null;
            var moved = Moved().IsMatch(sentence);
            var decided = IsDecided(sentence);
            found.AddRange(dates.Select(date => new Mention(date, drug, Quote(sentence), moved, before, decided)));
        }
        // A date given with a drug once in the document is that drug's wherever it comes up again. Of the sentences about
        // one date, the one that says most about it.
        return found.Where(m => m.Drug is not null || !found.Any(o => o.Drug is not null && o.Date == m.Date))
            .OrderByDescending(m => (m.Decided, m.Moved, m.Before is not null)).DistinctBy(m => (m.Date, m.Drug))
            .OrderBy(m => m.Date).ToList();
    }

    /// <summary>The FDA has already acted: "approved … ahead of its PDUFA date".</summary>
    private static bool IsDecided(string sentence) =>
        Approved().Match(sentence) is { Success: true } approved
        && sentence[(approved.Index + approved.Length)..].Split(',', ';')
            .Any(part => AheadOf().Match(part) is { Success: true } ahead && TargetDate().IsMatch(part, ahead.Index + ahead.Length));

    private static (IReadOnlyList<DateOnly> Dates, DateOnly? Before) Dates(string sentence, DateOnly filed)
    {
        var all = DatePattern().Matches(sentence)
            .Select(m => (m.Index, End: m.Index + m.Length, Date: Day(m)))
            .Where(d => d.Date is { } day && day >= filed && day <= filed.AddYears(MaxYearsAhead))
            .Select(d => (d.Index, d.End, Date: d.Date!.Value)).ToList();
        if (all.Count == 0)
            return ([], null);
        // "extended the PDUFA date from March 15, 2027 to June 15, 2027": the new date, and the one from before.
        if (all.Count > 1 && Moved().IsMatch(sentence))
        {
            var to = all.FindLast(d => sentence[..d.Index].TrimEnd().EndsWith(" to", StringComparison.OrdinalIgnoreCase));
            return to.End == 0 ? ([], null) : ([to.Date], all.First(d => d != to).Date);
        }

        var dates = new List<DateOnly>();
        foreach (Match target in Target().Matches(sentence))
        {
            var before = all.Where(d => d.End <= target.Index).Select(d => (d.Date, Gap: target.Index - d.End, d.End)).LastOrDefault();
            var after = all.Where(d => d.Index >= target.Index + target.Length)
                .Select(d => (d.Date, Gap: d.Index - target.Index - target.Length, d.End)).FirstOrDefault();
            var near = after.End > 0 && (before.End == 0 || after.Gap <= before.Gap) ? after : before;
            if (near.End == 0 || near.Gap > Reach)
                continue;
            dates.Add(near.Date);
            // "PDUFA dates of March 1, 2027 and June 4, 2027".
            for (var end = near.End; all.FirstOrDefault(d => d.Index > end && Joined().IsMatch(sentence[end..d.Index])) is { End: > 0 } next; end = next.End)
                dates.Add(next.Date);
        }
        return (dates.Distinct().ToList(), null);
    }

    /// <summary>The company's drugs that the sentence names, by the name to show, in the order they come.</summary>
    private static List<string> Named(string sentence, IReadOnlyDictionary<string, string> drugs) =>
        drugs.Select(d => (d.Value, At: At(sentence, d.Key))).Where(d => d.At >= 0).OrderBy(d => d.At).Select(d => d.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static int At(string sentence, string name)
    {
        for (var at = sentence.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = sentence.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + name.Length;
            if ((at == 0 || !char.IsLetterOrDigit(sentence[at - 1])) && (end == sentence.Length || !char.IsLetterOrDigit(sentence[end])))
                return at;
        }
        return -1;
    }

    /// <summary>The line's sentences. A full stop after "Inc." or "U.S." ends none.</summary>
    internal static List<string> Sentences(string line)
    {
        var sentences = new List<string>();
        var start = 0;
        foreach (Match end in SentenceEnd().Matches(line))
        {
            // The last word is enough to look at.
            if (Abbreviation().IsMatch(line[Math.Max(start, end.Index - 20)..(end.Index + 1)]))
                continue;
            sentences.Add(line[start..end.Index].Trim());
            start = end.Index + end.Length;
        }
        sentences.Add(line[start..].Trim());
        return sentences.Where(s => s.Length > 0).ToList();
    }

    private static string Quote(string sentence) => StoredText.Cut(sentence, MaxQuoteLength, ellipsis: true);

    private static DateOnly? Day(Match m)
    {
        var month = m.Groups["m1"].Success ? m.Groups["m1"].Value : m.Groups["m2"].Value;
        var day = m.Groups["d1"].Success ? m.Groups["d1"].Value : m.Groups["d2"].Value;
        var year = m.Groups["y1"].Success ? m.Groups["y1"].Value : m.Groups["y2"].Value;
        return DateOnly.TryParseExact($"{month[..3]} {day} {year}", "MMM d yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }

    private const string Months =
        @"(?:January|February|March|April|May|June|July|August|September|October|November|December|(?:Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sept|Sep|Oct|Nov|Dec)\.?)";

    [GeneratedRegex(@"<(script|style|ix:header|head)\b.*?</\1\s*>|<!--.*?-->", RegexOptions.IgnoreCase | RegexOptions.Singleline, 5000)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"\s+", RegexOptions.None, 5000)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"</?(?:p|div|br|tr|td|th|li|ul|ol|table|h[1-6]|hr|title)\b[^>]*>", RegexOptions.IgnoreCase, 5000)]
    private static partial Regex Blocks();

    [GeneratedRegex("<[^>]*>", RegexOptions.None, 5000)]
    private static partial Regex Tags();

    /// <summary>The words that name a user fee program's target date, with what goes with them.</summary>
    [GeneratedRegex(@"(?:\b(?:Prescription Drug|Biosimilar) User Fee (?:Act|Amendments)\b|\b(?:PDUFA|BsUFA)\b|\btarget action date\b|\b(?:FDA|review|action) goal date\b)" +
        @"(?:[\s,(“""]*(?:Prescription Drug User Fee (?:Act|Amendments)|PDUFA|BsUFA|target|action|goal|decision|review|dates?|of|under|the|VI|VII)\b[)”""]*)*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Target();

    /// <summary>The first whole date in a text.</summary>
    internal static DateOnly? FirstDate(string text) =>
        DatePattern().Matches(text).Select(Day).FirstOrDefault(day => day is not null);

    [GeneratedRegex($@"\b(?:(?<m1>{Months})\s+(?<d1>\d{{1,2}})(?:st|nd|rd|th)?,?\s+(?<y1>20\d\d)|(?<d2>\d{{1,2}})(?:st|nd|rd|th)?\s+(?<m2>{Months}),?\s+(?<y2>20\d\d))\b",
        RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"\b(?:exten(?:d|ds|ded|ding|sion)|moved|revised|changed|postponed|delayed|updated|new (?:PDUFA|BsUFA|target|goal))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Moved();

    [GeneratedRegex(@"\b(?:approved|approval|approves|cleared)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Approved();

    [GeneratedRegex(@"\b(?:ahead of|in advance of|before|earlier than|prior to)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AheadOf();

    [GeneratedRegex(@"\b(?:PDUFA|BsUFA|User Fee|target action date|goal date)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex TargetDate();

    [GeneratedRegex(@"^\s*(?:,|and|&|,\s*and|or)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Joined();

    [GeneratedRegex(@"(?<=[.!?][”""’)]?)\s+(?=[“""‘(•]?[A-Z0-9])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\b(?:Inc|Corp|Ltd|Co|Cos|L\.P|LLC|S\.A|N\.V|U\.S|U\.K|E\.U|Dr|Mr|Ms|Mrs|Prof|No|Nos|vs|St|Jan|Feb|Mar|Apr|Jun|Jul|Aug|Sept|Sep|Oct|Nov|Dec|e\.g|i\.e|a\.m|p\.m|approx|et al)\.\s*$",
        RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Abbreviation();
}
