using System.Text.RegularExpressions;
using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore;

/// <summary>
/// Subjects that say nothing about what a development is about (S2 F3): study comparators and controls (placebo, sham,
/// saline, vehicle, standard or usual care, no intervention), procedures that cancer-network studies list on every
/// registration (biospecimen collection, questionnaires) and healthy volunteers. They stay stored, listed on their
/// records and usable as the <c>subject</c> filter; Network ranks them after every other subject, and "Related
/// developments" never matches on them. Built from the most frequent subjects of the bundled collection and the
/// recorded ClinicalTrials.gov pages; docs/status.md lists it. Matched on <see cref="Subject.NormalizedLabel"/>
/// (<see cref="SubjectKey.Normalize"/>).
/// </summary>
public static partial class SubjectStoplist
{
    /// <summary>Interventions named exactly so.</summary>
    public static IReadOnlyList<string> Interventions { get; } =
    [
        "saline", "normal saline", "saline solution", "0.9% saline", "0.9% sodium chloride", "sodium chloride 0.9%",
        "vehicle", "vehicle control", "standard of care", "standard-of-care", "standard care", "standard treatment",
        "usual care", "best supportive care", "best practice", "no intervention", "no treatment", "no dose adjustment",
        "control", "control group", "observation", "patient observation", "biospecimen collection",
        "questionnaire administration", "survey administration", "quality-of-life assessment",
        "laboratory biomarker analysis", "pharmacological study", "electronic health record review"
    ];

    /// <summary>Conditions named exactly so.</summary>
    public static IReadOnlyList<string> Conditions { get; } =
    [
        "healthy", "healthy volunteer", "healthy volunteers", "healthy subjects", "healthy participants", "healthy adults"
    ];

    /// <summary>
    /// Interventions that start with one of these words: "Placebo", "Placebo (0.9% sodium chloride)", "Placebo to
    /// X", "Matching placebo", "Sham procedure" (not "Shampoo"). PostgreSQL's <c>\M</c> is the end of a word.
    /// </summary>
    public const string InterventionPattern = @"^(matching )?(placebo|sham)\M";

    public static bool Contains(SubjectKind kind, string label)
    {
        var normalized = SubjectKey.Normalize(label);
        return kind switch
        {
            SubjectKind.Intervention => Interventions.Contains(normalized) || InterventionWords().IsMatch(normalized),
            SubjectKind.Condition => Conditions.Contains(normalized),
            _ => false
        };
    }

    [GeneratedRegex(@"^(matching )?(placebo|sham)\b")]
    private static partial Regex InterventionWords();
}
