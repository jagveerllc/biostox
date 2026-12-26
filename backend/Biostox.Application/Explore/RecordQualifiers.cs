using Biostox.Domain.Intelligence;

namespace Biostox.Application.Explore;

/// <summary>What each kind of record does and doesn't establish, said once on the item page.</summary>
public static class RecordQualifiers
{
    public static string For(DevelopmentKind kind) => kind switch
    {
        DevelopmentKind.ClinicalStudy =>
            "A registration is not evidence of efficacy, approval or current availability. Its status is the registry’s value when the record was collected.",
        DevelopmentKind.ResearchAward =>
            "A funding record names the research topic. It does not establish completed results or that the project achieved its aims.",
        DevelopmentKind.News =>
            "A news item is its publisher’s headline and summary. Biostox links to the article and doesn’t verify its claims.",
        DevelopmentKind.Approval =>
            "An approval is the FDA’s action on one application. The labeling approved with it says what it was for; the drug’s current label may cover more, or less. It is not a recommendation.",
        DevelopmentKind.Preprint =>
            "A preprint has not been peer reviewed. Its findings are the authors’ own and may change in later versions or in a journal.",
        DevelopmentKind.Filing =>
            "A filing is the company’s own report to the SEC. Biostox lists its form, items and dates and links to it; what it reports is the company’s account, not an independent finding or investment advice.",
        DevelopmentKind.FdaDate =>
            "An FDA date is a plan. A decision date is what the company says in a filing, and the FDA may decide earlier, later or not at all. A meeting’s date is the FDA’s own notice, which it may change.",
        _ => "An announcement is its publisher’s own account. Its claims are not independent findings."
    };
}
