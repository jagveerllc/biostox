namespace Biostox.Application.Explore.Names;

/// <summary>
/// Kinds of treatment and what they aim at, which people search for but no list of drugs or conditions names in all the
/// ways records do. Each row is one thing, its full name first: whoever types one of them also finds the others.
/// </summary>
internal static class TreatmentWords
{
    // Quoted names are found word by word in this order; "CAR T" alone would find every "car", because a single t is no word.
    private static readonly string[][] Rows =
    [
        ["Chimeric antigen receptor", "CAR-T", "\"CAR T cell\"", "\"CAR T-cell\"", "\"CART cell\""],
        ["Antibody-drug conjugate", "ADC"],
        ["T-cell engager", "\"T cell engager\"", "\"T-cell engaging\"", "\"T cell engaging\"", "BiTE"],
        ["Small interfering RNA", "siRNA", "RNAi", "RNA interference"],
        ["Glucagon-like peptide-1", "Glucagon-like peptide 1", "GLP-1", "GLP 1", "GLP1"],
        ["Programmed death 1", "Programmed death-1", "Programmed cell death protein 1", "PD-1", "PD 1", "PD1", "Anti-PD-1", "Anti-PD1"],
        ["Programmed death ligand 1", "Programmed death-ligand 1", "PD-L1", "PD L1", "PDL1", "Anti-PD-L1", "Anti-PDL1"],
        ["Human epidermal growth factor receptor 2", "HER2", "HER-2", "HER 2", "ERBB2", "Anti-HER2"],
        ["Sodium-glucose cotransporter 2", "Sodium-glucose cotransporter-2", "Sodium-glucose co-transporter 2", "SGLT2", "SGLT-2", "SGLT 2"],
        ["Bruton tyrosine kinase", "Bruton's tyrosine kinase", "BTK"]
    ];

    private static readonly IReadOnlyDictionary<string, string[]> ByKey = Rows
        .SelectMany(row => row.Select(name => (Key: SubjectNameKey.Of(name), Row: row))).DistinctBy(n => n.Key).ToDictionary(n => n.Key, n => n.Row);

    /// <summary>The thing with this name, by its key (<see cref="SubjectNameKey"/>), also in the plural.</summary>
    public static (string Means, IReadOnlyList<string> Names)? Find(string key) =>
        ByKey.GetValueOrDefault(key) is { } row || (key.EndsWith('s') && ByKey.TryGetValue(key[..^1], out row!)) ? (row[0], row) : null;
}
