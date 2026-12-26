using Jagveer.Platform.Runtime.Ai;
using Microsoft.Extensions.Options;

namespace Biostox.Application.Ingestion;

/// <summary>The <c>Ingestion</c> section: the live sources the worker keeps Explore fresh from.</summary>
public sealed class IngestionOptions
{
    public const string SectionName = "Ingestion";

    /// <summary>Runs the scheduler in the <c>worker</c> and <c>all</c> roles. A failing source never stops startup.</summary>
    public bool Enabled { get; set; } = true;

    public IngestionSourcesOptions Sources { get; set; } = new();

    /// <summary>RSS 2.0 and Atom feeds by id (source key <c>feed:&lt;id&gt;</c>). Settings for an id override or extend the defaults.</summary>
    public Dictionary<string, FeedOptions> Feeds { get; set; } = FeedOptions.Defaults();

    public IngestionAiOptions Ai { get; set; } = new();
}

public sealed class IngestionSourcesOptions
{
    public SourceOptions ClinicalTrials { get; set; } = new() { BaseUrl = "https://clinicaltrials.gov/api/v2" };

    public SourceOptions NihReporter { get; set; } = new() { BaseUrl = "https://api.reporter.nih.gov/v2" };

    public SourceOptions Nsf { get; set; } = new() { BaseUrl = "https://api.nsf.gov/services/v1" };

    /// <summary>openFDA: original approvals of new drug and biologic applications, and of diagnostic premarket approvals.</summary>
    public SourceOptions OpenFda { get; set; } = new() { BaseUrl = "https://api.fda.gov" };

    /// <summary>bioRxiv preprints, through the bioRxiv API.</summary>
    public SourceOptions BioRxiv { get; set; } = new() { BaseUrl = "https://api.biorxiv.org" };

    /// <summary>medRxiv preprints, through the same API.</summary>
    public SourceOptions MedRxiv { get; set; } = new() { BaseUrl = "https://api.biorxiv.org" };

    /// <summary>
    /// SEC EDGAR: the filings of the issuers that have a CIK, one request per company (<c>data.sec.gov/submissions</c>).
    /// Off until <see cref="SecSourceOptions.UserAgent"/> names the operator, as SEC's fair access policy asks.
    /// </summary>
    public SecSourceOptions Sec { get; set; } = new() { BaseUrl = "https://data.sec.gov" };

    /// <summary>The FDA's notices of advisory committee meetings, through the Federal Register's API.</summary>
    public SourceOptions FdaMeetings { get; set; } = new() { BaseUrl = "https://www.federalregister.gov/api/v1" };

    /// <summary>
    /// PubMed, through NCBI's E-utilities (keyless): the journal articles indexed under each stored study's NCT number.
    /// </summary>
    public PubMedSourceOptions PubMed { get; set; } = new() { BaseUrl = "https://eutils.ncbi.nlm.nih.gov/entrez/eutils" };

    /// <summary>The bio.tools registry, for Catalogs.</summary>
    public SourceOptions BioTools { get; set; } = new() { BaseUrl = "https://bio.tools/api" };

    internal IEnumerable<(string Name, SourceOptions Source)> ByName =>
    [
        (nameof(ClinicalTrials), ClinicalTrials), (nameof(NihReporter), NihReporter), (nameof(Nsf), Nsf), (nameof(OpenFda), OpenFda),
        (nameof(BioRxiv), BioRxiv), (nameof(MedRxiv), MedRxiv), (nameof(Sec), Sec), (nameof(FdaMeetings), FdaMeetings),
        (nameof(PubMed), PubMed), (nameof(BioTools), BioTools)
    ];
}

public sealed class IngestionAiOptions
{
    /// <summary>Optional AI enrichment (a summary and extra topic links, each quoting the source). Needs <c>Ai:Provider</c>.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Whether the model also suggests which names of drugs and conditions mean the same. A curator decides about each
    /// (<c>Catalogs:Curators</c>). Needs <c>Ai:Provider</c>.
    /// </summary>
    public bool SuggestNames { get; set; }

    /// <summary>Tokens (prompt and output) ingestion's AI may use per UTC day, across the instance.</summary>
    public int MaxTokensPerDay { get; set; } = 200_000;
}

public sealed class IngestionOptionsValidator(IOptions<AiOptions> ai) : IValidateOptions<IngestionOptions>
{
    public ValidateOptionsResult Validate(string? name, IngestionOptions options)
    {
        var errors = new List<string>();
        errors.AddRange(options.Sources.ByName.SelectMany(s => s.Source.Errors($"{IngestionOptions.SectionName}:Sources:{s.Name}")));
        foreach (var (id, feed) in options.Feeds)
        {
            if (!FeedSources.IsValidId(id))
                errors.Add($"Ingestion:Feeds:{id}: the id must be 1–55 lowercase letters, digits or hyphens.");
            errors.AddRange(feed.Errors($"{IngestionOptions.SectionName}:Feeds:{id}"));
        }
        if (options.Ai.Enabled && !ai.Value.Enabled)
            errors.Add("Ingestion:Ai:Enabled needs an AI provider (Ai:Provider is 'none').");
        if (options.Ai.SuggestNames && !ai.Value.Enabled)
            errors.Add("Ingestion:Ai:SuggestNames needs an AI provider (Ai:Provider is 'none').");
        if (options.Ai.MaxTokensPerDay is < 1000 or > 100_000_000)
            errors.Add("Ingestion:Ai:MaxTokensPerDay must be 1000–100000000.");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
