using System.Text.RegularExpressions;
using Biostox.Application.Explore;

namespace Biostox.Application.Ingestion;

/// <summary>
/// A structure rule: the words that link a text to <see cref="StructureId"/> (the collection's own pattern first, then
/// the headline terms merged into it, so a title the collection linked keeps the same matched text), and the domain the
/// link implies, if any.
/// </summary>
public sealed record StructureRule(string StructureId, Regex Pattern, Regex? Extra, string? Domain)
{
    public Match Match(string text)
    {
        var match = Pattern.Match(text);
        return match.Success || Extra is null ? match : Extra.Match(text);
    }
}

/// <summary>
/// The one deterministic rule set, versioned by <see cref="ExploreTaxonomy.ClassificationRevision"/>.
/// It merges the bundled collection's builder (<c>scripts/discovery/build-corpus.py</c>: <c>DOMAIN_RULES</c>,
/// <c>STRUCTURE_RULES</c>, <c>EXCLUDE</c> and the reviewed exclusions) with the former headline rules of content
/// ingestion. Every pattern matches whole words, ignoring case. A link is a topic index, not a claim about mechanism,
/// efficacy or location. Changing anything here raises the revision, and stored rule links are reclassified.
/// </summary>
public static class DevelopmentRules
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    public static int Revision => ExploreTaxonomy.ClassificationRevision;

    /// <summary>Domains named by an award's or a headline's title (<c>DOMAIN_RULES</c>).</summary>
    public static IReadOnlyList<(string Domain, Regex Pattern)> DomainRules { get; } =
    [
        ("biopharma", Rx(@"\b(therap\w*|drug\w*|vaccine\w*|cancer|tumor|tumour|cardiac|heart|brain|neuro\w*|kidney|renal|liver|hepatic|pancrea\w*|skin|lung|diabet\w*|disease\w*|immune|immuno\w*|wound)\b")),
        ("diagnostics", Rx(@"\b(diagnos\w*|biosens\w*|biomarker\w*|detection|detecting|detect|sensor\w*)\b")),
        ("synbio", Rx(@"\b(synthetic biology|genome editing|gene editing|crispr\w*|engineering\s+(?:novel\s+)?(?:cell\w*|microb\w*|protein\w*|enzyme\w*|bacter\w*)|protein engineering|enzyme engineering)\b")),
        ("industrial", Rx(@"\b(biomanufactur\w*|ferment\w*|bioprocess\w*|biofuel\w*|bioplastic\w*|biomaterial\w*|biocatal\w*|bioreactor\w*|methane|biocement\w*)\b")),
        ("food", Rx(@"\b(food\w*|cultured meat|cultivated meat|foodborne|dairy|fermented|probiotic\w*)\b")),
        ("agriculture", Rx(@"\b(agricultur\w*|crop\w*|plant\w*|aquacultur\w*|livestock|cattle|poultry|oyster\w*|mussel\w*|fish\w*|wheat|rice|maize|soybean\w*|rhizosph\w*|seed\w*)\b")),
        ("environment", Rx(@"\b(soil\w*|wastewater|groundwater|bioremediat\w*|remediat\w*|ecosystem\w*|marine|ocean\w*|environment\w*|ecolog\w*|nitrogen cycling|carbon cycling|microbial consorti\w*|microbial electrochem\w*)\b")),
        ("tools", Rx(@"\b(microscop\w*|imaging|sequenc\w*|genom\w*|genetic\w*|rna|dna|protein\w*|mitochond\w*|membrane\w*|microfluid\w*|bioelectronic\w*|spectrom\w*|transcript\w*|microbiom\w*|crispr\w*|enzyme\w*)\b"))
    ];

    /// <summary>
    /// <c>STRUCTURE_RULES</c> with the headline terms added, the regions of the body that came later (eyes to bones),
    /// and the structures only the headline rules covered (Industry, Consumer, Laboratory, Agriculture, Climate), which
    /// imply their domain. A region's words name it or a disease of it, and never "blood" or "joint" alone: those are
    /// mostly blood pressure, blood tests and joint projects.
    /// </summary>
    public static IReadOnlyList<StructureRule> StructureRules { get; } =
    [
        new("brain", Rx(@"\bbrain\b"), Rx(@"\b(alzheimer|parkinson|glioblastoma)\b"), null),
        new("heart", Rx(@"\bheart\b"), Rx(@"\b(cardiac|cardiovascular)\b"), null),
        new("lungs", Rx(@"\blungs?\b"), Rx(@"\bpulmonary\b"), null),
        new("liver", Rx(@"\bliver\b"), Rx(@"\bhepatic\b"), null),
        new("kidneys", Rx(@"\bkidneys?\b"), Rx(@"\brenal\b"), null),
        new("pancreas", Rx(@"\bpancrea\w*\b"), null, null),
        new("skin", Rx(@"\bskin\b"), Rx(@"\bdermatology\b"), null),
        new("eyes", Rx(@"\b(eyes?|ocular|retina\w*|retinopath\w*|retinitis|retinoblastoma\w*|macular|glaucoma\w*|cornea\w*|kerat(?:itis|oconus|oconjunctivitis)|conjunctiv\w*|uveiti\w*|uveal|ophthalm\w*|cataracts?|myopi\w*|presbyopi\w*|blepharitis)\b"), null, null),
        new("breast", Rx(@"\b(breasts?|mammary)\b"), null, null),
        new("bowel", Rx(@"\b(bowels?|colon|colonic|colorectal|colitis|crohn\w*|rectal|intestin\w*|gut)\b"), null, null),
        new("bladder", Rx(@"\b(bladder|urothelial)\b"), null, null),
        new("uterus", Rx(@"\b(uterus|uterine|endometri\w*|ovar(?:y|ies|ian)|cervical (?:cancers?|carcinomas?|intraepithelial)|cervix)\b"), null, null),
        new("prostate", Rx(@"\bprostat\w*\b"), null, null),
        new("blood", Rx(@"\b(blood (?:cancers?|disorders?|diseases?|clot\w*)|leuka?emi\w*|lymphomas?|myelomas?|myelodysplas\w*|myelofibrosis|polycythemia|ha?ematolog\w*|ha?ematopoie\w*|ana?emi[ac]s?|sickle cell|ha?emophili\w*|thalassa?emi\w*|thrombocytop\w*|thrombocythemia|neutropeni\w*|thrombo(?:sis|embol\w*)|bone marrow|ha?emoglobin\w*)\b"), null, null),
        new("bones", Rx(@"\b(bones?(?! marrow)|osteo\w*|arthriti\w*|arthroplast\w*|cartilage|knees?|hips?|fractures?|achondroplasia|spondyl\w*|skeletal dysplasia\w*|low back pain|intervertebral|gout\w*)\b"), null, null),
        new("cell-genome", Rx(@"\b(genome|genomic|dna|gene editing|crispr\w*)\b"), null, null),
        new("cell-rna", Rx(@"\b(rna|mrna|ribosom\w*)\b"), null, null),
        new("cell-energy", Rx(@"\bmitochond\w*\b"), null, null),
        new("cell-boundary", Rx(@"\b(cell membrane|plasma membrane|membrane protein|membrane fusion|membrane dynamics|membrane remodeling)\b"), null, null),
        new("cell-trafficking", Rx(@"\b(protein trafficking|protein glycosylation|protein processing|golgi|endoplasmic reticulum)\b"), Rx(@"\bprotein folding\b"), null),
        new("soil", Rx(@"\b(soil\w*|rhizosph\w*)\b"), Rx(@"\bbioremediation\b"), null),
        new("water", Rx(@"\b(wastewater|groundwater|freshwater|marine|aquacultur\w*|ocean\w*)\b"), null, null),
        new("cultivation", Rx(@"\b(ferment\w*|cell culture|cultured meat|cultivated meat|bioreactor\w*|microbioreactor\w*)\b"), null, null),
        new("products", Rx(@"\b(biofuel\w*|bioplastic\w*|biomaterial\w*|biomanufactur\w*|food production|chemical production)\b"), Rx(@"\bbioproducts?\b"), null),
        new("quality", Rx(@"\b(food safety|foodborne|quality control|process analytics|process monitoring)\b"), null, null),
        new("industry-fuels", Rx(@"\bbiofuels?\b"), null, "industrial"),
        new("industry-materials", Rx(@"\b(biomaterials?|bioplastics?)\b"), null, "industrial"),
        new("industry-textiles", Rx(@"\bbiofabricated textiles?\b"), null, "industrial"),
        new("industry-chemicals", Rx(@"\b(biobased chemicals|bio-based chemicals)\b"), null, "industrial"),
        new("consumer-food", Rx(@"\b(cultivated meat|food safety|precision fermentation)\b"), null, "food"),
        new("consumer-care", Rx(@"\b(personal care|cosmetics?)\b"), null, "industrial"),
        new("consumer-cleaning", Rx(@"\b(enzyme detergents?|enzymatic cleaning)\b"), null, "industrial"),
        new("consumer-living", Rx(@"\b(mycelium furniture|biobased furniture)\b"), null, "industrial"),
        new("lab-benches", Rx(@"\b(laboratory reagents?|reagents)\b"), null, "tools"),
        new("lab-sequencing", Rx(@"\b(sequencing|sequencers?)\b"), null, "tools"),
        new("lab-automation", Rx(@"\b(lab automation|laboratory automation|liquid handling)\b"), null, "tools"),
        new("lab-microscopy", Rx(@"\b(microscopy|microscopes?)\b"), null, "tools"),
        new("agriculture", Rx(@"\b(crops?|agriculture)\b"), null, "agriculture"),
        new("climate", Rx(@"\b(carbon capture|climate)\b"), null, "environment")
    ];

    /// <summary>Genome terms in prokaryote research don't place it in the pictured (animal) nucleus.</summary>
    public static Regex Prokaryote { get; } = Rx(@"\b(bacter\w*|microb\w*|prokaryot\w*|Clostridium|Escherichia)\b");

    /// <summary>
    /// The domain an SEC filer's Standard Industrial Classification code implies, for the codes that aren't drugs and
    /// biologics (2833, 2834, 2836 and research services, 8731, are biopharma, as is any code not listed): diagnostic
    /// substances and laboratory instruments.
    /// </summary>
    public static IReadOnlyDictionary<string, string> FilerIndustries { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["2835"] = "diagnostics",
        ["3826"] = "tools",
        ["3821"] = "tools",
        ["8071"] = "diagnostics"
    };

    /// <summary>
    /// The domain a preprint's bioRxiv or medRxiv category implies, for the categories that name one; the others leave
    /// it to the title. Added with the preprint sources; it reaches no record of another source, so the revision stayed.
    /// </summary>
    public static IReadOnlyDictionary<string, string> PreprintCategories { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["synthetic biology"] = "synbio",
        ["bioengineering"] = "industrial",
        ["bioinformatics"] = "tools",
        ["genomics"] = "tools",
        ["cancer biology"] = "biopharma",
        ["immunology"] = "biopharma",
        ["pharmacology and toxicology"] = "biopharma",
        ["clinical trials"] = "biopharma",
        ["pathology"] = "diagnostics",
        ["plant biology"] = "agriculture",
        ["ecology"] = "environment",
        ["oncology"] = "biopharma",
        ["pharmacology and therapeutics"] = "biopharma",
        ["infectious diseases (except hiv/aids)"] = "biopharma",
        ["hiv/aids"] = "biopharma",
        ["allergy and immunology"] = "biopharma",
        ["hematology"] = "biopharma",
        ["transplantation"] = "biopharma",
        ["radiology and imaging"] = "diagnostics",
        ["genetic and genomic medicine"] = "tools"
    };

    /// <summary>A study title naming food or nutrition (ClinicalTrials.gov).</summary>
    public static Regex StudyFood { get; } = Rx(@"\b(probiotic|food|nutrition)\w*\b");

    /// <summary>A study title naming genome editing (ClinicalTrials.gov).</summary>
    public static Regex StudySynbio { get; } = Rx(@"\b(CRISPR|gene editing|genome editing)\b");

    /// <summary>NSF titles about plants or crops aren't biopharma even when they name a disease.</summary>
    public static Regex PlantOrCrop { get; } = Rx(@"\b(plant\w*|crop\w*)\b");

    /// <summary>NSF awards for education, events or unrelated fields (<c>EXCLUDE</c>).</summary>
    public static Regex AwardOutOfScope { get; } =
        Rx(@"\b(workshop\w*|conference\w*|travel|fellowship\w*|training|curriculum|education|educational|instructional|REU|pedagogy|community college|earthquake|quantum computing)\b");

    /// <summary>An NSF title whose only domain is environment must also name something biological.</summary>
    public static Regex Biological { get; } = Rx(@"\b(bio\w*|microb\w*|bacter\w*|fung\w*|soil|ecosystem|ecolog\w*)\b");

    /// <summary>Awards reviewed as out of scope when the collection was built (NSF and NIH native ids).</summary>
    public static IReadOnlyDictionary<string, string> ReviewedExclusions { get; } = new Dictionary<string, string>
    {
        ["2511843"] = "Generic materials-characterization equipment; retained title does not establish a biological application.",
        ["2511312"] = "Generic materials-science microscopy; retained title does not establish a biological application.",
        ["2509979"] = "Generic elemental environmental analysis; retained title does not establish biotechnology.",
        ["2511702"] = "Generic elemental mass spectrometry; retained title does not establish a biological application.",
        ["2601258"] = "Generic oceanographic elemental analysis; retained title does not establish biotechnology.",
        ["2532908"] = "Electrochemical methane oxidation, not source-supported biological conversion.",
        ["2543343"] = "Metal-organic-framework membranes, not cell membranes or source-supported biotechnology.",
        ["2527226"] = "Food distribution logistics, not biotechnology.",
        ["2431762"] = "Chemical catalytic membrane reactors, not source-supported biotechnology.",
        ["2509743"] = "Broad agriculture AI testbed; insufficient biological method context in retained fields.",
        ["2531126"] = "Food-science software infrastructure; insufficient biological method context in retained fields.",
        ["2552852"] = "Assistive communication device; insufficient biotechnology context in retained fields.",
        ["11395366"] = "Mentoring award; no specific biotechnology development established by retained title.",
        ["11275618"] = "Caregiver support intervention rather than biotechnology development.",
        ["11297277"] = "Transplant allocation policy research rather than biotechnology development.",
        ["11237572"] = "Clinic/readmission service intervention rather than biotechnology development.",
        ["11399869"] = "Health disparities intervention; retained fields do not establish biotechnology development.",
        ["11412582"] = "Working group title with insufficient biotechnology development context."
    };

    private static Regex Rx(string pattern) => new(pattern, Options, Timeout);
}
