using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore.Store;

/// <summary>A subject a source names: a sponsor, collaborator, awardee, intervention, condition or publisher.</summary>
public sealed record DraftSubject(SubjectKind Kind, string Label, string Relation)
{
    /// <summary>A feed item's publisher: it names every item of its feed, so "Related developments" doesn't match on it.</summary>
    public const string PublisherRelation = "Publisher";
}

/// <summary>
/// A place a source gives: coordinates it supplies (<c>exact</c>) or a gazetteer point for a named city
/// (<c>city</c>). Nothing is geocoded from free text.
/// </summary>
public sealed record DraftPlace(string Label, double Latitude, double Longitude, string Role, string Context, string Locator,
    string Precision)
{
    /// <summary>For a study's location, whether it takes participants now; null when the source doesn't say.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Recruiting { get; init; }
}

public sealed record DraftEvidence(string Text, string Kind, string Locator);

/// <summary>A structure link and why: the matched text and the explanation shown on the item page.</summary>
public sealed record DraftAssociation(string StructureId, string Role, string Context, string Explanation, string Locator,
    string? MatchedText);

/// <summary>What the classifier (or a reviewer) decided: the domains and the structure links, all with one basis.</summary>
public sealed record DevelopmentClassification(IReadOnlyList<string> Domains, IReadOnlyList<DraftAssociation> Associations)
{
    public static DevelopmentClassification None { get; } = new([], []);

    /// <summary>A clinical study's <see cref="StudyFilters"/> values.</summary>
    public IReadOnlyList<string> Study { get; init; } = [];
}

/// <summary>
/// One development as a source adapter produces it. <see cref="Id"/> follows
/// <see cref="DevelopmentIds"/> so a live record replaces the bundled one with the same id. <see cref="Facts"/>
/// holds the kind's own fields as a JSON object (see <see cref="DevelopmentFacts"/> for the names Explore shows).
/// Text is as received: never HTML, never trusted.
/// </summary>
public sealed record DevelopmentDraft(
    string Id,
    DevelopmentKind Kind,
    string Title,
    string Summary,
    string Url,
    string Publisher,
    string SourceKey,
    string NativeId,
    DateOnly EventDate,
    JsonObject Facts,
    DraftEvidence Evidence,
    string License,
    IReadOnlyList<DraftSubject> Subjects,
    IReadOnlyList<DraftPlace> Places)
{
    /// <summary>Historical import. Only affects the first insertion and is never part of the source hash.</summary>
    [JsonIgnore]
    public bool IsBackfill { get; init; }

    private static readonly JsonSerializerOptions HashJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>SHA-256 (lowercase hex) of the draft's JSON: same source content, same hash.</summary>
    public string ContentHash() =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this, HashJson)))).ToLowerInvariant();
}

/// <summary>A draft with the classification to store with it.</summary>
public sealed record ClassifiedDraft(DevelopmentDraft Draft, DevelopmentClassification Classification);

/// <summary>
/// New rule-based domains and structure links for a stored development (a classification revision change),
/// computed from the content whose <see cref="ContentHash"/> is given (when it is).
/// </summary>
public sealed record DevelopmentReclassification(string Id, DevelopmentClassification Classification, int Revision, string? ContentHash = null);

/// <summary>What a write did with each draft.</summary>
/// <summary>
/// What a write did. <see cref="FirstRejection"/> names the first draft the store refused and why, so a source whose
/// records are all refused shows up in the log rather than only as a count.
/// </summary>
public sealed record DevelopmentWriteResult(int Inserted, int Updated, int Unchanged, int Skipped, int Rejected, string? FirstRejection = null)
{
    /// <summary>Tracked facts that changed in the updated developments (<see cref="TrackedFacts"/>).</summary>
    public int Changes { get; init; }

    public static DevelopmentWriteResult operator +(DevelopmentWriteResult a, DevelopmentWriteResult b) =>
        new(a.Inserted + b.Inserted, a.Updated + b.Updated, a.Unchanged + b.Unchanged, a.Skipped + b.Skipped, a.Rejected + b.Rejected,
            a.FirstRejection ?? b.FirstRejection) { Changes = a.Changes + b.Changes };
}

/// <summary>
/// Canonical development ids, so live records and the bundled collection agree: <c>ctg-&lt;nctid lowercased&gt;</c>,
/// <c>nih-&lt;appl_id&gt;</c>, <c>nsf-&lt;award id&gt;</c>, <c>news-&lt;first 16 hex of sha256(canonical url)&gt;</c>,
/// <c>fda-&lt;application&gt;-&lt;submission&gt;</c> (<c>fda-nda221251-1</c>) or <c>fda-&lt;pma number&gt;</c>
/// (<c>fda-p250046</c>), <c>&lt;server&gt;-&lt;doi suffix with dots as hyphens&gt;</c>
/// (<c>biorxiv-2026-11-28-768704</c>), <c>sec-&lt;accession number&gt;</c> (<c>sec-0001551152-26-000033</c>),
/// <c>fda-decision-&lt;cik&gt;-&lt;first date&gt;</c>, with the drug when the company has two on one day, and
/// <c>fda-meeting-&lt;Federal Register document&gt;</c> (<c>fda-meeting-2026-25515</c>).
/// </summary>
public static class DevelopmentIds
{
    public static string ClinicalTrial(string nctId) => "ctg-" + nctId.Trim().ToLowerInvariant();

    public static string NihAward(string applicationId) => "nih-" + applicationId.Trim().ToLowerInvariant();

    public static string NsfAward(string awardId) => "nsf-" + awardId.Trim().ToLowerInvariant();

    public static string DrugApproval(string applicationNumber, string submissionNumber) =>
        "fda-" + applicationNumber.Trim().ToLowerInvariant() + "-" + submissionNumber.Trim().ToLowerInvariant();

    public static string DeviceApproval(string pmaNumber) => "fda-" + pmaNumber.Trim().ToLowerInvariant();

    /// <summary><paramref name="server"/> is <c>biorxiv</c> or <c>medrxiv</c>; the DOI's suffix (after the slash) names the preprint.</summary>
    public static string Preprint(string server, string doi) =>
        server + "-" + doi[(doi.IndexOf('/') + 1)..].Trim().ToLowerInvariant().Replace('.', '-').Replace('_', '-');

    /// <summary>An EDGAR accession number (<c>0001551152-26-000033</c>) names one filing.</summary>
    public static string Filing(string accessionNumber) => "sec-" + accessionNumber.Trim().ToLowerInvariant();

    public static string FdaDecision(string nativeId) => "fda-decision-" + nativeId;

    /// <summary>The number of the Federal Register document that announced the meeting.</summary>
    public static string FdaMeeting(string documentNumber) => "fda-meeting-" + documentNumber.Trim().ToLowerInvariant();

    public static string News(string canonicalUrl) =>
        "news-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalUrl)), 0, 8).ToLowerInvariant();
}

/// <summary>The codes an FDA date's facts use.</summary>
public static class FdaDates
{
    public const string Decision = "DECISION";
    public const string Meeting = "ADVISORY_COMMITTEE";

    public const string Expected = "EXPECTED";

    /// <summary>The FDA changed a meeting's date in a notice whose data doesn't say to which day.</summary>
    public const string DateChanged = "DATE_CHANGED";

    /// <summary>The FDA decided before the day came.</summary>
    public const string Decided = "DECIDED";
}

/// <summary>
/// Fact names (keys of <see cref="DevelopmentDraft.Facts"/>) the item page knows, so every source and the bundled
/// collection use one name per fact. Sources may add others.
/// </summary>
public static class DevelopmentFacts
{
    // Clinical studies
    public const string NctId = "nctId";
    public const string Phases = "phases";
    public const string Status = "status";
    public const string StudyType = "studyType";
    public const string Enrollment = "enrollment";
    public const string Conditions = "conditions";
    public const string Interventions = "interventions";
    public const string Sponsor = "sponsor";
    public const string SponsorClass = "sponsorClass";
    public const string FirstPostedDate = "firstPostedDate";
    public const string LastUpdatedDate = "lastUpdatedDate";
    public const string CompletionDate = "completionDate";
    public const string PrimaryCompletionDate = "primaryCompletionDate";

    /// <summary><c>ESTIMATED</c> or <c>ACTUAL</c>, as the registry gives it.</summary>
    public const string PrimaryCompletionDateType = "primaryCompletionDateType";

    /// <summary>Whether the registry holds posted results (a boolean).</summary>
    public const string HasResults = "hasResults";

    /// <summary>The posted values of a study's primary outcomes, arm by arm: an object that <c>TrialResults</c> describes.</summary>
    public const string Results = "results";

    public const string ResultsFirstPostedDate = "resultsFirstPostedDate";

    /// <summary>The reason the registry gives for a study that was terminated, suspended or withdrawn.</summary>
    public const string WhyStopped = "whyStopped";

    public const string Purpose = "purpose";
    public const string Allocation = "allocation";
    public const string Masking = "masking";
    public const string Sex = "sex";
    public const string MinimumAge = "minimumAge";
    public const string MaximumAge = "maximumAge";
    public const string HealthyVolunteers = "healthyVolunteers";

    /// <summary>The study's arms: <c>{ label, type }</c>.</summary>
    public const string Arms = "arms";

    /// <summary>What the study mainly measures: <c>{ measure, timeFrame }</c>.</summary>
    public const string PrimaryOutcomes = "primaryOutcomes";

    /// <summary>Other names the sponsor registered, by intervention: <c>{ "semaglutide": ["Ozempic"] }</c>.</summary>
    public const string OtherNames = "otherNames";

    /// <summary>The registry's MeSH terms for the conditions and the interventions: <c>{ term, id }</c>.</summary>
    public const string ConditionTerms = "conditionTerms";

    public const string InterventionTerms = "interventionTerms";

    /// <summary>The ids of the MeSH terms above <see cref="ConditionTerms"/>, which place a study in a therapeutic area.</summary>
    public const string ConditionAncestors = "conditionAncestors";

    // Awards
    public const string ProjectNumber = "projectNumber";
    public const string AwardId = "awardId";
    public const string ActivityCode = "activityCode";
    public const string Institute = "institute";
    public const string Program = "program";
    public const string Amount = "amount";
    public const string FiscalYear = "fiscalYear";
    public const string AwardDate = "awardDate";
    public const string EndDate = "endDate";
    public const string Organization = "organization";

    // Approvals
    public const string ApplicationNumber = "applicationNumber";
    public const string Submission = "submission";
    public const string ApprovalDate = "approvalDate";
    public const string Products = "products";
    public const string ActiveIngredients = "activeIngredients";
    public const string Routes = "routes";
    public const string SubmissionClass = "submissionClass";
    public const string ReviewPriority = "reviewPriority";
    public const string Designations = "designations";
    public const string PharmClasses = "pharmClasses";

    /// <summary>What the drug's current label says it is for, a list of lines.</summary>
    public const string Indications = "indications";

    public const string LabelUrl = "labelUrl";
    public const string LabelDate = "labelDate";
    public const string PmaNumber = "pmaNumber";
    public const string Device = "device";
    public const string Applicant = "applicant";
    public const string AdvisoryCommittee = "advisoryCommittee";
    public const string ProductCode = "productCode";

    // FDA dates
    /// <summary>The day (2027-03-31) by which the FDA is to decide, or on which its committee meets.</summary>
    public const string DueDate = "dueDate";

    /// <summary>What happens on it: <see cref="FdaDates.Decision"/> or <see cref="FdaDates.Meeting"/>.</summary>
    public const string FdaEvent = "fdaEvent";

    /// <summary>The drug a decision is about, as the company's own studies name it.</summary>
    public const string Drug = "drug";

    /// <summary>The advisory committee that meets.</summary>
    public const string Committee = "committee";

    /// <summary>What a committee meets about, in the words of the FDA's notice.</summary>
    public const string Topic = "topic";

    public const string Docket = "docket";

    // Preprints
    public const string Doi = "doi";
    public const string Version = "version";
    public const string PostedDate = "postedDate";
    public const string Category = "category";
    public const string PreprintType = "preprintType";
    public const string PreprintLicense = "preprintLicense";
    public const string PublishedDoi = "publishedDoi";
    public const string Institution = "institution";

    // SEC filings
    public const string Form = "form";
    public const string AccessionNumber = "accessionNumber";
    public const string FilingDate = "filingDate";

    /// <summary>EDGAR's period of report: the period a 10-Q or 10-K covers, or the date of the earliest event an 8-K reports.</summary>
    public const string ReportDate = "reportDate";

    /// <summary>An 8-K's items as words ("Results of operations"), in the filing's order.</summary>
    public const string Items = "items";

    /// <summary>The same items as EDGAR's codes ("2.02").</summary>
    public const string ItemCodes = "itemCodes";

    /// <summary>The filer's Central Index Key (10 digits): what links a filing to its company.</summary>
    public const string Cik = "cik";

    /// <summary>The filer's name as EDGAR gives it.</summary>
    public const string Filer = "filer";

    /// <summary>The filer's Standard Industrial Classification code, and its description.</summary>
    public const string Sic = "sic";

    public const string Industry = "industry";

    /// <summary>
    /// A study's "Results published": not a fact of the record but the history field of an article PubMed newly
    /// indexes under its NCT number (<see cref="StudyPublicationDraft"/>).
    /// </summary>
    public const string ResultsPublished = "resultsPublished";
    public const string PublicationNotice = "publicationNotice";

    // Both
    public const string StartDate = "startDate";
}
