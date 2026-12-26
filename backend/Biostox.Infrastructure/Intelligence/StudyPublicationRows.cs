using System.Text.RegularExpressions;
using Biostox.Application.Common;
using Biostox.Application.Explore.Store;
using Biostox.Domain;
using Biostox.Domain.Intelligence;

namespace Biostox.Infrastructure.Intelligence;

/// <summary>Cleans PubMed's untrusted text for <see cref="StudyPublication"/> and writes its history line.</summary>
public static partial class StudyPublicationRows
{
    /// <summary>
    /// The draft with its text cleaned (control characters, runs of white space) and cut to the columns, a date that
    /// isn't <c>YYYY</c>, <c>YYYY-MM</c> or <c>YYYY-MM-DD</c> and a DOI that isn't <c>10.…</c> dropped; null when it
    /// has no study id, no PMID or no title.
    /// </summary>
    public static StudyPublicationDraft? Normalize(StudyPublicationDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.DevelopmentId) || draft.DevelopmentId.Length > Development.MaxIdLength
            || !StudyPublication.IsPmid(draft.Pmid))
            return null;
        var title = Text(draft.Title, StudyPublication.MaxTitleLength);
        if (title is null)
            return null;
        var doi = Text(draft.Doi, int.MaxValue);
        return draft with
        {
            Title = title,
            Journal = Text(draft.Journal, StudyPublication.MaxJournalLength),
            PublishedOn = draft.PublishedOn is { } date && DatePattern().IsMatch(date) ? date : null,
            Doi = doi is { Length: <= StudyPublication.MaxDoiLength } && doi.StartsWith("10.", StringComparison.Ordinal) && !doi.Any(char.IsWhiteSpace)
                ? doi
                : null
        };
    }

    /// <summary>The history line of a newly found article: "Title (Journal, 2021-02; PMID 33301246)".</summary>
    public static string Describe(StudyPublicationDraft p)
    {
        var where = string.Join(", ", new[] { p.Journal, p.PublishedOn }.Where(x => !string.IsNullOrEmpty(x)));
        var suffix = where.Length > 0 ? $" ({where}; PMID {p.Pmid})" : $" (PMID {p.Pmid})";
        var room = DevelopmentChange.MaxValueLength - suffix.Length;
        return (p.Title.Length <= room ? p.Title : StoredText.Cut(p.Title, room - 1).TrimEnd() + "…") + suffix;
    }

    private static string? Text(string? value, int max)
    {
        if (value is null)
            return null;
        var text = Spaces().Replace(UntrustedText.Clean(value), " ").Trim();
        return text.Length == 0 ? null : StoredText.Cut(text, max).TrimEnd();
    }

    [GeneratedRegex(@"^\d{4}(-(0[1-9]|1[0-2])(-(0[1-9]|[12]\d|3[01]))?)?$")]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
