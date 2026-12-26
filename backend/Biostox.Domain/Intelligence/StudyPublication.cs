namespace Biostox.Domain.Intelligence;

/// <summary>
/// A journal article PubMed indexes under a stored clinical study's NCT number (its "secondary source ID"), found by
/// the PubMed source: the study's "Results published". Biostox keeps the article's PMID, title, journal, publication
/// date and DOI, never its abstract or authors. <see cref="PublishedOn"/> is as precise as PubMed is: <c>2021-02-04</c>,
/// <c>2021-02</c> or <c>2021</c>. <see cref="FirstSeenAt"/> is when Biostox first found it for this study.
/// </summary>
public sealed class StudyPublication
{
    public const int MaxPmidLength = 12;
    public const int MaxTitleLength = 500;
    public const int MaxJournalLength = 300;
    public const int MaxPublishedLength = 10;
    public const int MaxDoiLength = 200;

    private StudyPublication()
    {
    }

    public string DevelopmentId { get; private set; } = "";
    public string Pmid { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string? Journal { get; private set; }
    public string? PublishedOn { get; private set; }
    public string? Doi { get; private set; }
    public DateTimeOffset FirstSeenAt { get; private set; }

    public static StudyPublication Create(string developmentId, string pmid, string title, string? journal, string? publishedOn, string? doi,
        DateTimeOffset firstSeenAt)
    {
        if (string.IsNullOrWhiteSpace(developmentId) || developmentId.Length > Development.MaxIdLength)
            throw new ArgumentException("A publication belongs to a study.", nameof(developmentId));
        if (!IsPmid(pmid))
            throw new RuleException(400, "A PMID is 1 to 12 digits.");
        var publication = new StudyPublication { DevelopmentId = developmentId, Pmid = pmid, FirstSeenAt = firstSeenAt };
        publication.Update(title, journal, publishedOn, doi);
        return publication;
    }

    /// <summary>Takes PubMed's current title, journal, date and DOI; true when any of them changed.</summary>
    public bool Update(string title, string? journal, string? publishedOn, string? doi)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > MaxTitleLength)
            throw new RuleException(400, $"A title has 1 to {MaxTitleLength} characters.");
        if (journal is { Length: > MaxJournalLength } || publishedOn is { Length: > MaxPublishedLength } || doi is { Length: > MaxDoiLength })
            throw new RuleException(400, "A journal, date or DOI is too long.");
        var changed = Title != title || Journal != journal || PublishedOn != publishedOn || Doi != doi;
        (Title, Journal, PublishedOn, Doi) = (title, journal, publishedOn, doi);
        return changed;
    }

    public static bool IsPmid(string? pmid) => pmid is { Length: > 0 and <= MaxPmidLength } && pmid.All(char.IsAsciiDigit) && pmid[0] != '0';
}

/// <summary>A PubMed notice applies to every study citing the PMID. Retain the original record and first observation.</summary>
public sealed record PublicationNotice(string Pmid, PublicationWarning Warning, DateTimeOffset FirstSeenAt);

public enum PublicationWarning { Retraction, ExpressionOfConcern }
