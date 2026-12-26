using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore;

/// <summary>A lens over the result set. The structure lenses group <see cref="ExploreStructure"/>s.</summary>
public sealed record ExploreLens(string Id, string Label);

/// <summary>A selectable structure in a lens (Heart, Mitochondria, Soil, ...), with the scene feature it highlights.</summary>
public sealed record ExploreStructure(string Id, string Lens, string Label,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)] string? ParentId,
    string ReferenceFeatureId, string Context, IReadOnlyList<string> PresetIds);

/// <summary>
/// Explore's vocabulary, versioned by <see cref="ClassificationRevision"/>: the ten lenses, the 39 structures of the
/// seven structure lenses, the eight domains and the fifteen therapeutic families (<see cref="BiotechTaxonomy"/>).
/// Changing the structures or the classification rules raises the revision, and rule-based associations are
/// reclassified.
/// </summary>
public static class ExploreTaxonomy
{
    /// <summary>6: eight more regions of the body (eyes, breast, bowel, bladder, uterus, prostate, blood and bones).</summary>
    public const int ClassificationRevision = 6;

    public const string Markets = "markets";
    public const string Globe = "globe";
    public const string Network = "network";

    public static IReadOnlyList<ExploreLens> Lenses { get; } = Array.AsReadOnly<ExploreLens>(
    [
        new(Markets, "Markets"),
        new(Globe, "Globe"),
        new(Network, "Network"),
        new("body", "Body"),
        new("cell", "Cell"),
        new("ecosystem", "Ecosystem"),
        new("bioprocess", "Production"),
        new("industry", "Industry"),
        new("consumer", "Consumer"),
        new("laboratory", "Laboratory")
    ]);

    /// <summary>The lenses whose result counts are structure links.</summary>
    public static IReadOnlyList<string> StructureLenses { get; } =
        Array.AsReadOnly(["body", "cell", "ecosystem", "bioprocess", "industry", "consumer", "laboratory"]);

    public static IReadOnlyList<ExploreStructure> Structures { get; } = Array.AsReadOnly<ExploreStructure>(
    [
        new("brain", "body", "Brain", null, "body-nervous",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("heart", "body", "Heart", null, "body-circulatory",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("lungs", "body", "Lungs", null, "body-respiratory",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("liver", "body", "Liver", null, "body-digestive",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("kidneys", "body", "Kidneys", null, "body-urinary",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("pancreas", "body", "Pancreas", null, "body-endocrine",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("skin", "body", "Skin", null, "body-integument",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("eyes", "body", "Eyes", null, "body-sensory",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("breast", "body", "Breast", null, "body-reproductive",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("bowel", "body", "Bowel", null, "body-digestive",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("bladder", "body", "Bladder", null, "body-urinary",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("uterus", "body", "Uterus and ovaries", null, "body-reproductive",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("prostate", "body", "Prostate", null, "body-reproductive",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("blood", "body", "Blood", null, "body-circulatory",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("bones", "body", "Bones and joints", null, "body-skeletal",
            "Human anatomical context. Each association states indication, cell origin or administration role.",
            ["human-schematic"]),
        new("cell-genome", "cell", "Nucleus / DNA", null, "cell-genome",
            "Reference animal-cell anatomy. Each association identifies its own research context; topic indexing does not establish organism, mechanism or physical localization in the pictured organelle.",
            ["animal-cell"]),
        new("cell-boundary", "cell", "Cell membrane", null, "cell-boundary",
            "Reference animal-cell anatomy. Each association identifies its own research context; topic indexing does not establish organism, mechanism or physical localization in the pictured organelle.",
            ["animal-cell"]),
        new("cell-energy", "cell", "Mitochondria", null, "cell-energy",
            "Reference animal-cell anatomy. Each association identifies its own research context; topic indexing does not establish organism, mechanism or physical localization in the pictured organelle.",
            ["animal-cell"]),
        new("cell-rna", "cell", "RNA biology", null, "cell-protein",
            "Reference animal-cell anatomy. Each association identifies its own research context; topic indexing does not establish organism, mechanism or physical localization in the pictured organelle.",
            ["animal-cell"]),
        new("cell-trafficking", "cell", "Protein processing / trafficking", null, "cell-trafficking",
            "Reference animal-cell anatomy. Each association identifies its own research context; topic indexing does not establish organism, mechanism or physical localization in the pictured organelle.",
            ["animal-cell"]),
        new("soil", "ecosystem", "Soil / source areas", null, "eco-compartments",
            "Terrestrial remediation context; roles distinguish excavation from biological treatment.",
            ["terrestrial"]),
        new("water", "ecosystem", "Water / aquatic environments", null, "eco-compartments",
            "Freshwater, groundwater, wastewater and marine research contexts; the specific environment is stated by each source association.",
            ["freshwater"]),
        new("cultivation", "bioprocess", "Cultivation", null, "process-upstream",
            "Cell-culture and fermentation processes; funding plans are distinct from operating evidence.",
            ["fermentation", "cell-culture"]),
        new("products", "bioprocess", "Products / outputs", null, "process-output",
            "Reported products or intended outputs, qualified per association.",
            ["fermentation", "cell-culture"]),
        new("quality", "bioprocess", "Quality / controls", null, "process-quality",
            "Manufacturing review or controls, not a generic quality endorsement.",
            ["cell-culture"]),
        new("industry-fuels", "industry", "Fuels & energy", null, "industry-fuels",
            "Biofuels and biological conversion for energy applications; project stage and intended use remain source-qualified.",
            ["industrial-campus"]),
        new("industry-materials", "industry", "Biomaterials", null, "industry-materials",
            "Biobased polymers, mycelium materials and biological construction materials; research and marketed products remain distinct.",
            ["industrial-campus"]),
        new("industry-textiles", "industry", "Textiles & fibers", null, "industry-textiles",
            "Fibers and fabrics made using biotechnology; the model is an application reference, not a specific mill.",
            ["industrial-campus"]),
        new("industry-chemicals", "industry", "Biobased chemicals", null, "industry-chemicals",
            "Biological production of chemical ingredients; source reports determine process and application context.",
            ["industrial-campus"]),
        new("consumer-food", "consumer", "Food & nutrition", null, "consumer-food",
            "Food production, food quality and nutritional products; clinical supplements and food applications retain their own context.",
            ["home-cutaway"]),
        new("consumer-care", "consumer", "Personal care", null, "consumer-care",
            "Cosmetic and hygiene ingredients; source-reported applications do not establish clinical benefit.",
            ["home-cutaway"]),
        new("consumer-cleaning", "consumer", "Home cleaning", null, "consumer-cleaning",
            "Laundry and household cleaning enzymes or biosurfactants; the model is not an endorsement of a product.",
            ["home-cutaway"]),
        new("consumer-living", "consumer", "Home materials", null, "consumer-living",
            "Biobased furnishing and interior materials with explicit home-use evidence; no mapping is inferred from a material alone.",
            ["home-cutaway"]),
        new("lab-benches", "laboratory", "Benches & reagents", null, "lab-benches",
            "Laboratory reagents, sample preparation and experimental bench tools; broad laboratory research alone does not establish a mapping.",
            ["research-laboratory"]),
        new("lab-sequencing", "laboratory", "Sequencing", null, "lab-sequencing",
            "DNA/RNA sequencing, protein sequencing and explicitly identified sequencing preparation tools retain their distinct method context.",
            ["research-laboratory"]),
        new("lab-automation", "laboratory", "Lab automation", null, "lab-automation",
            "Physical laboratory automation and automated experimental workflows; generic computational models or AI research are not sufficient.",
            ["research-laboratory"]),
        new("lab-microscopy", "laboratory", "Microscopy", null, "lab-microscopy",
            "Microscopy and spatial imaging technologies with specific method context; clinical imaging is not automatically optical microscopy.",
            ["research-laboratory"]),
        new("agriculture", "ecosystem", "Agriculture", null, "agriculture",
            "Crop improvement, crop protection, agricultural microbes and farming systems research.",
            ["terrestrial"]),
        new("climate", "ecosystem", "Climate", null, "climate",
            "Climate impacts on living systems, responses to warming and carbon sequestration across soils and aquatic environments.",
            ["terrestrial"])
    ]);

    private static readonly Dictionary<string, ExploreStructure> ById = Structures.ToDictionary(s => s.Id, StringComparer.Ordinal);

    public static IReadOnlyList<BiotechDomain> Domains => BiotechTaxonomy.Domains;

    public static bool IsStructure(string id) => ById.ContainsKey(id);

    public static bool IsLens(string id) => Lenses.Any(l => l.Id == id);

    public static bool IsDomain(string id) => BiotechTaxonomy.HasDomain(id);

    /// <summary>The structure's lens, or null for an unknown structure.</summary>
    public static string? LensOf(string structureId) => ById.TryGetValue(structureId, out var s) ? s.Lens : null;
}
