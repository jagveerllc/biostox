using System.Globalization;
using Biostox.Application.Common;
using Biostox.Application.Explore.Names;
using Biostox.Application.Markets;
using Biostox.Application.Programs;
using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>The page of a drug, condition, organization or other subject. The id of another name opens the subject it is a name of.</summary>
public sealed record GetSubject(string Sub, string Slug, string Id) : IRequest<SubjectPage>;

public sealed class GetSubjectValidator : AbstractValidator<GetSubject>
{
    public GetSubjectValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Id).NotEmpty().MaximumLength(160);
    }
}

/// <summary>
/// A subject, the records that name it by kind, and its other pages: the listed company an organization is
/// (<see cref="Symbol"/>) and the reviewed program of a drug (<see cref="ProgramId"/>). An approved drug has its
/// <see cref="Labels"/>, the drug alone before combinations and the newest approvals first, and the
/// <see cref="Expiries"/> that the FDA lists for its applications.
/// </summary>
public sealed record SubjectPage(string Id, string Label, SubjectKind Kind, int Count, IReadOnlyList<string> AlsoCalled,
    IReadOnlyDictionary<string, int> Kinds, string? Symbol, string? ProgramId)
{
    public IReadOnlyList<DrugLabel> Labels { get; init; } = [];

    public DrugExpiries? Expiries { get; init; }
}

/// <summary>What a drug's current label says it is for, line by line, and the approvals it is the label of.</summary>
public sealed record DrugLabel(string Url, DateOnly? Date, IReadOnlyList<string> Products, IReadOnlyList<string> Indications,
    IReadOnlyList<LabelledApproval> Approvals);

public sealed record LabelledApproval(string Id, string Number, DateOnly Approved);

/// <summary>
/// The patents and exclusivities still to expire, soonest first, and the FDA's lists that they are in. Only listed
/// companies' drugs have them here.
/// </summary>
public sealed record DrugExpiries(IReadOnlyList<FdaList> Lists, IReadOnlyList<RegulatoryEvent> Items);

/// <summary>The Orange or Purple Book, and the day or month ("2026-10") of the release read.</summary>
public sealed record FdaList(string Name, string Date, string Url);

public sealed class GetSubjectHandler(WorkspaceAccess access, IExploreReader reader, TimeProvider clock) : IRequestHandler<GetSubject, SubjectPage>
{
    /// <summary>The labels a page has. Metformin alone has more than thirty.</summary>
    private const int MaxLabels = 20;

    public async Task<SubjectPage> Handle(GetSubject request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var subject = ExploreFilterRules.SubjectId().IsMatch(request.Id) ? await reader.SubjectAsync(request.Id, cancellationToken) : null;
        if (subject is null)
            throw new RuleException(404, "That subject isn't known.");
        var counts = await reader.CountsAsync(ExploreCriteria.All with { Subject = subject.Id }, cancellationToken);
        var page = new SubjectPage(subject.Id, subject.Label, subject.Kind, counts.Total, subject.AlsoCalled, counts.Facets.Kinds,
            subject.Identity is { Relationship: "spelling" } company ? company.Symbol : null, Program(subject));
        if (subject.Kind is not (SubjectKind.Intervention or SubjectKind.Product) || counts.Facets.Kinds.GetValueOrDefault(nameof(DevelopmentKind.Approval)) == 0)
            return page;
        var approvals = await reader.ApprovalsAsync(subject.Id, cancellationToken);
        return page with { Labels = Labels(approvals), Expiries = Expiries(approvals) };
    }

    private static List<DrugLabel> Labels(IReadOnlyList<DrugApproval> approvals) =>
        approvals.Where(a => a.LabelUrl is not null && a.Indications.Count > 0)
            .GroupBy(a => a.LabelUrl!)
            .OrderBy(g => g.Min(a => a.Ingredients)).ThenByDescending(g => g.Max(a => a.Approved))
            .Take(MaxLabels)
            .Select(g => new DrugLabel(g.Key, g.First().LabelDate, g.SelectMany(a => a.Products).Distinct().ToList(), g.First().Indications,
                g.Select(a => new LabelledApproval(a.Id, a.Number, a.Approved)).ToList()))
            .ToList();

    private DrugExpiries? Expiries(IReadOnlyList<DrugApproval> approvals)
    {
        var calendar = RegulatoryCalendar.ForApplications(approvals.Select(a => a.Number).ToHashSet(StringComparer.Ordinal),
            DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        if (calendar.Items.Count == 0)
            return null;
        var biologics = calendar.Items.Count(e => e.Application.StartsWith("BLA", StringComparison.Ordinal));
        List<FdaList> lists = [];
        if (biologics < calendar.Items.Count)
            lists.Add(new FdaList("Orange Book", calendar.OrangeDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), calendar.OrangeSource));
        if (biologics > 0)
            lists.Add(new FdaList("Purple Book", calendar.PurpleMonth, calendar.PurpleSource));
        return new DrugExpiries(lists, calendar.Items);
    }

    private static string? Program(ExploreSubjectCount subject)
    {
        if (subject.Kind is not (SubjectKind.Intervention or SubjectKind.Product))
            return null;
        var names = subject.AlsoCalled.Append(subject.Label).Select(SubjectNameKey.Of).ToHashSet(StringComparer.Ordinal);
        return ProgramRegistry.All.FirstOrDefault(p => p.Aliases.Append(p.Name).Any(name => names.Contains(SubjectNameKey.Of(name))))?.Id;
    }
}
