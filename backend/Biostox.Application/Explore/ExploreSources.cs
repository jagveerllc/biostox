namespace Biostox.Application.Explore;

/// <summary>
/// A source the Sources drawer names. <see cref="Area"/> is <c>explore</c> for sources of developments and
/// <c>catalogs</c> for bio.tools, which feeds Catalogs (its counts are entries, and Explore's freshness leaves it out).
/// </summary>
public sealed record ExploreSource(string Key, string Label, string Publisher, bool Enabled, string Terms, string Area = ExploreSources.ExploreArea);

/// <summary>
/// The sources this instance knows and which of them are enabled. The default lists the bundled collection, the
/// API sources and bio.tools, disabled; ingestion registers its own registry (the last registration wins) built from
/// its settings, adding one source per configured feed.
/// </summary>
public interface IExploreSourceRegistry
{
    IReadOnlyList<ExploreSource> Sources { get; }
}

public static class ExploreSources
{
    public const string Curated = "curated";
    public const string ClinicalTrials = "ctgov";
    public const string Nih = "nih";
    public const string Nsf = "nsf";
    public const string OpenFdaKey = "openfda";

    /// <summary>The sweep of a source's earlier years, for the FDA's approvals and for awards: a part of the source, not one of its own.</summary>
    public static string HistoryOf(string key) => key + "-history";
    public const string BioRxivKey = "biorxiv";
    public const string MedRxivKey = "medrxiv";
    public const string SecKey = "sec";

    /// <summary>The FDA decision dates that companies state in their filings: a part of <see cref="SecKey"/>.</summary>
    public const string SecDecisionsKey = "sec-decisions";
    public const string FdaMeetingsKey = "fda-meetings";

    /// <summary>PubMed adds articles to stored studies, never developments of its own: it isn't a <see cref="DevelopmentKeys"/> key.</summary>
    public const string PubMedKey = "pubmed";
    public const string BioToolsKey = Catalogs.BioToolsRecords.SourceKey;

    /// <summary>
    /// The keys a stored development may carry, besides one per feed (<c>feed:&lt;key&gt;</c>): the bundled collection and
    /// every API source of developments. The store's writer refuses any other, so a new source belongs here.
    /// </summary>
    public static IReadOnlySet<string> DevelopmentKeys { get; } =
        new HashSet<string>([Curated, ClinicalTrials, Nih, Nsf, OpenFdaKey, BioRxivKey, MedRxivKey, SecKey, FdaMeetingsKey], StringComparer.Ordinal);

    public const string ExploreArea = "explore";
    public const string CatalogsArea = "catalogs";

    public static ExploreSource Bundled { get; } = new(Curated, "Bundled collection", "Biostox", true,
        "437 records selected in November 2026 from ClinicalTrials.gov, NIH RePORTER, NSF and U.S. agency and company " +
        "announcements, with Biostox-written summaries. Factual fields only; each record links to its source.");

    public static ExploreSource ClinicalTrialsGov(bool enabled) => new(ClinicalTrials, "ClinicalTrials.gov",
        "U.S. National Library of Medicine", enabled,
        "Study registrations. Biostox keeps factual fields (identifiers, titles, dates, phase, status, sponsors, " +
        "interventions, conditions and site locations) and links to each record; see the NLM data and copyright " +
        "notice, https://www.nlm.nih.gov/databases/download.html.");

    public static ExploreSource NihReporter(bool enabled) => new(Nih, "NIH RePORTER", "U.S. National Institutes of Health", enabled,
        "Research awards. Biostox keeps factual award fields and the awardee's city, and links to each project; see " +
        "https://www.nih.gov/about-nih/frequently-asked-questions.");

    public static ExploreSource NsfAwards(bool enabled) => new(Nsf, "NSF Awards", "U.S. National Science Foundation", enabled,
        "Research awards. Biostox keeps factual award fields and the awardee's city, and links to each award; see " +
        "https://www.nsf.gov/policies/digital.");

    public static ExploreSource OpenFda(bool enabled) => new(OpenFdaKey, "FDA approvals", "U.S. Food and Drug Administration", enabled,
        "Original approvals of new drug and biologic applications (Drugs@FDA) and of in vitro diagnostic premarket approvals, " +
        "through openFDA. Biostox keeps factual fields (application, sponsor, products, ingredients, dates, review " +
        "classification and what a drug's label says it is for) and links to each FDA record. openFDA data is public domain (CC0), https://open.fda.gov/license/; " +
        "it implies no FDA endorsement.");

    public static ExploreSource BioRxiv(bool enabled) => new(BioRxivKey, "bioRxiv", "bioRxiv", enabled,
        "Preprints in the life sciences, not peer reviewed. Biostox keeps each preprint's DOI, title, version, date, " +
        "category, type, the corresponding author's institution and its licence, and links to it; never the abstract, " +
        "authors or full text. Each preprint's own licence governs its reuse.");

    public static ExploreSource MedRxiv(bool enabled) => new(MedRxivKey, "medRxiv", "medRxiv", enabled,
        "Preprints in medicine and health, not peer reviewed and not clinical guidance. Biostox keeps the same fields as " +
        "for bioRxiv and links to each preprint; each preprint's own licence governs its reuse.");

    public static ExploreSource SecFilings(bool enabled) => new(SecKey, "SEC filings", "U.S. Securities and Exchange Commission", enabled,
        "Current, quarterly and annual reports (8-K, 6-K, 10-Q, 10-K, 20-F and their amendments) of the listed companies Biostox " +
        "knows, from EDGAR's submissions API. Biostox keeps each filing's form, items, dates and accession number and links to " +
        "the filing. It copies none of its text, except the sentence in which a company says when the FDA is to decide on its " +
        "application. EDGAR data is public, https://www.sec.gov/about/privacy-information#dissemination; no SEC " +
        "endorsement is implied. Off until the operator names itself to the SEC (Ingestion:Sources:Sec:UserAgent).");

    public static ExploreSource FdaMeetings(bool enabled) => new(FdaMeetingsKey, "FDA advisory meetings", "U.S. Food and Drug Administration", enabled,
        "Meetings of the FDA's advisory committees, from the FDA's notices in the Federal Register. Biostox keeps each notice's " +
        "number, committee, topic, date and docket and links to it. Federal Register notices are in the public domain, " +
        "https://www.federalregister.gov/reader-aids/legal-status.");

    public static ExploreSource PubMed(bool enabled) => new(PubMedKey, "PubMed", "U.S. National Library of Medicine", enabled,
        "Journal articles PubMed indexes under a stored study's NCT number, shown on the study as \"Results published\" " +
        "(reviews, protocols, comments and preprints left out). Biostox keeps each article's PMID, title, journal, date and " +
        "DOI and links to PubMed; never its abstract, authors or text. Courtesy of the U.S. National Library of Medicine, " +
        "which endorses nothing here; see https://www.nlm.nih.gov/databases/download/terms_and_conditions.html.");

    public static ExploreSource BioTools(bool enabled) => new(BioToolsKey, "bio.tools", "ELIXIR", enabled,
        "Bioinformatics tools and databases for Catalogs. The registry's metadata is CC BY 4.0, credited on each entry; " +
        "Biostox keeps each tool's name, description, homepage, licence, first credited organization and EDAM topics, " +
        "and links to its registry page; see https://biotools.readthedocs.io/en/latest/license.html.", CatalogsArea);
}

/// <summary>The sources before ingestion is configured: the bundled collection, and the government sources off.</summary>
public sealed class BundledSourceRegistry : IExploreSourceRegistry
{
    public IReadOnlyList<ExploreSource> Sources { get; } =
    [
        ExploreSources.ClinicalTrialsGov(false),
        ExploreSources.NihReporter(false),
        ExploreSources.NsfAwards(false),
        ExploreSources.OpenFda(false),
        ExploreSources.BioRxiv(false),
        ExploreSources.MedRxiv(false),
        ExploreSources.SecFilings(false),
        ExploreSources.FdaMeetings(false),
        ExploreSources.PubMed(false),
        ExploreSources.BioTools(false),
        ExploreSources.Bundled
    ];
}
