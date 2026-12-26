using Biostox.Application.Workspaces;
using System.Text.Json;
using System.Text.Json.Serialization;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Follows;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Markets;

/// <summary>
/// One company's records at a glance: how many of each kind name it, its clinical studies with their
/// stage and status (the newest <see cref="MaxStudies"/>), the active studies whose primary completion falls within
/// <see cref="UpcomingMonths"/> months (from all of its studies), the FDA's dates in them, and the latest tracked changes to
/// its records. It reads the store only, so it answers with or without market data; an unknown symbol answers 404.
/// </summary>
public sealed record GetCompanyPipeline(string Sub, string Slug, string Symbol) : IRequest<CompanyPipelineView>
{
    public const int MaxStudies = 300;
    public const int MaxUpcoming = 20;
    public const int MaxChanges = 20;
    public const int UpcomingMonths = 12;
}

/// <summary>A company's pipeline; <see cref="StudyCount"/> counts all of its studies, listed or not.</summary>
public sealed record CompanyPipelineView(
    string Symbol,
    IReadOnlyList<CompanyKindCount> Kinds,
    int StudyCount,
    IReadOnlyList<PipelineStudyView> Studies,
    IReadOnlyList<PipelineStudyView> Upcoming,
    IReadOnlyList<FdaDateView> FdaDates,
    IReadOnlyList<CompanyChangeView> Changes);

/// <summary>How many of a company's records are of <see cref="Kind"/> (a <c>DevelopmentKind</c> name).</summary>
public sealed record CompanyKindCount(string Kind, int Count);

/// <summary>
/// A clinical study as the pipeline shows it. <see cref="Stage"/> is its furthest phase as the registry codes it
/// (<c>PHASE3</c>, <c>EARLY_PHASE1</c>, <c>NA</c> when it has none); <see cref="Phases"/> are all of them
/// (<c>PHASE2</c>, <c>PHASE3</c> for a phase 2/3 study). <see cref="StatusGroup"/> is <c>active</c>, <c>completed</c>,
/// <c>stopped</c> or <c>other</c>. Dates are as the registry gives them (<c>2027-03</c> or <c>2027-03-31</c>).
/// Interventions, conditions and the reason a study stopped are source text: data, never markup.
/// </summary>
public sealed record PipelineStudyView(
    string Id,
    string Title,
    DateOnly EventDate,
    string Stage,
    IReadOnlyList<string> Phases,
    string? Status,
    string StatusGroup,
    IReadOnlyList<string> Interventions,
    IReadOnlyList<string> Conditions,
    int? Enrollment,
    string? PrimaryCompletionDate,
    string? PrimaryCompletionDateType,
    string? CompletionDate,
    bool? HasResults,
    string? WhyStopped,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sponsor);

/// <summary>A tracked change (<see cref="Field"/> went from <see cref="Before"/> to <see cref="After"/>) to one of a company's records.</summary>
public sealed record CompanyChangeView(string DevelopmentId, string Title, string Field, string? Before, string? After, DateTimeOffset DetectedAt);

public sealed class GetCompanyPipelineValidator : AbstractValidator<GetCompanyPipeline>
{
    public GetCompanyPipelineValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Symbol).NotNull();
    }
}

public sealed class GetCompanyPipelineHandler(WorkspaceAccess access, IMarketReader reader, IFeedReader feed, TimeProvider clock)
    : IRequestHandler<GetCompanyPipeline, CompanyPipelineView>
{
    public async Task<CompanyPipelineView> Handle(GetCompanyPipeline request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        if (!ExploreFilterRules.Symbol().IsMatch(request.Symbol) || await reader.IssuerAsync(request.Symbol, cancellationToken) is null)
            throw new RuleException(404, "Company not found");

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var records = await reader.CompanyRecordsAsync(
            request.Symbol, GetCompanyPipeline.MaxStudies, GetCompanyPipeline.MaxChanges, cancellationToken);
        var ahead = new ReadoutQuery(ReadoutList.Upcoming, today, today.AddMonths(GetCompanyPipeline.UpcomingMonths),
            ExploreCriteria.All with { Company = request.Symbol }, null, GetCompanyPipeline.MaxUpcoming);
        var upcoming = await feed.ReadoutsAsync(ahead, cancellationToken);
        var fdaDates = await feed.ReadoutsAsync(ahead with { List = ReadoutList.FdaDates }, cancellationToken);

        var kinds = RecordKinds.InOrder(records.Kinds.Keys)
            .Select(k => new CompanyKindCount(k, records.Kinds[k])).ToList();
        var studies = records.Studies.Select(PipelineStudies.View)
            .OrderByDescending(s => PipelineStudies.Rank(s.Stage))
            .ThenBy(s => PipelineStatus.Order(s.StatusGroup))
            .ThenBy(s => s.PrimaryCompletionDate ?? s.CompletionDate ?? "9999", StringComparer.Ordinal)
            .ThenBy(s => s.Id, StringComparer.Ordinal)
            .ToList();
        return new CompanyPipelineView(request.Symbol, kinds,
            records.Kinds.GetValueOrDefault(nameof(Domain.Intelligence.DevelopmentKind.ClinicalStudy)),
            studies, upcoming.Rows.Select(r => PipelineStudies.View(r.Record)).ToList(),
            fdaDates.Rows.Select(r => FdaDateView.Of(r.Record)).ToList(), records.Changes);
    }
}

/// <summary>
/// The registry's overall statuses (ClinicalTrials.gov <c>OverallStatus</c>) grouped as the pipeline shows them.
/// </summary>
public static class PipelineStatus
{
    public const string ActiveGroup = "active";
    public const string CompletedGroup = "completed";
    public const string StoppedGroup = "stopped";
    public const string OtherGroup = "other";

    /// <summary>Statuses of a study that is still to read out.</summary>
    public static IReadOnlyList<string> Active { get; } =
        ["RECRUITING", "NOT_YET_RECRUITING", "ACTIVE_NOT_RECRUITING", "ENROLLING_BY_INVITATION"];

    public static IReadOnlyList<string> Completed { get; } = ["COMPLETED"];
    public static IReadOnlyList<string> Stopped { get; } = ["TERMINATED", "WITHDRAWN", "SUSPENDED"];

    public static string Group(string? status) => status switch
    {
        null => OtherGroup,
        _ when Active.Contains(status) => ActiveGroup,
        _ when Completed.Contains(status) => CompletedGroup,
        _ when Stopped.Contains(status) => StoppedGroup,
        _ => OtherGroup
    };

    public static int Order(string group) => group switch
    {
        ActiveGroup => 0,
        CompletedGroup => 1,
        StoppedGroup => 2,
        _ => 3
    };
}

/// <summary>Reads a study's stored facts into a <see cref="PipelineStudyView"/>.</summary>
public static class PipelineStudies
{
    /// <summary>The most interventions and conditions a study lists.</summary>
    public const int MaxListed = 5;

    public const string NoPhase = "NA";

    private static readonly string[] PhaseOrder = ["EARLY_PHASE1", "PHASE1", "PHASE2", "PHASE3", "PHASE4"];

    /// <summary>Later phases rank higher; a study without a phase ranks lowest.</summary>
    public static int Rank(string stage)
    {
        var index = Array.IndexOf(PhaseOrder, stage);
        return index < 0 ? -1 : index;
    }

    public static PipelineStudyView View(FactRecord row)
    {
        var facts = FactReader.Parse(row.FactsJson);
        var phases = FactReader.Strings(facts, DevelopmentFacts.Phases, int.MaxValue)
            .Where(p => PhaseOrder.Contains(p)).OrderBy(Rank).ToList();
        var status = FactReader.String(facts, DevelopmentFacts.Status);
        return new PipelineStudyView(
            row.Id,
            row.Title,
            row.EventDate,
            phases.Count == 0 ? NoPhase : phases[^1],
            phases,
            status,
            PipelineStatus.Group(status),
            FactReader.Strings(facts, DevelopmentFacts.Interventions, MaxListed),
            FactReader.Strings(facts, DevelopmentFacts.Conditions, MaxListed),
            facts.ValueKind == JsonValueKind.Object && facts.TryGetProperty(DevelopmentFacts.Enrollment, out var e)
                && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var enrollment) ? enrollment : null,
            FactReader.String(facts, DevelopmentFacts.PrimaryCompletionDate),
            FactReader.String(facts, DevelopmentFacts.PrimaryCompletionDateType),
            FactReader.String(facts, DevelopmentFacts.CompletionDate),
            facts.ValueKind == JsonValueKind.Object && facts.TryGetProperty(DevelopmentFacts.HasResults, out var r)
                && r.ValueKind is JsonValueKind.True or JsonValueKind.False ? r.GetBoolean() : null,
            FactReader.String(facts, DevelopmentFacts.WhyStopped),
            FactReader.String(facts, DevelopmentFacts.Sponsor));
    }
}
