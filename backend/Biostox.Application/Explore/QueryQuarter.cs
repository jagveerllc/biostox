using Biostox.Application.Workspaces;
using Biostox.Domain.Intelligence;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>
/// What changed in the quarter that the filters' <see cref="ExploreFilters.Since"/> names (<c>2026q3</c>; without it, the running one): what
/// they find, counted by the dates its sources give, against the quarter before. The filters' kinds don't apply.
/// </summary>
public sealed record QueryQuarter(string Sub, string Slug, ExploreFilters Filters) : IRequest<QuarterReview>
{
    /// <summary>How many each list shows.</summary>
    public const int Take = 10;
}

public sealed class QueryQuarterValidator : AbstractValidator<QueryQuarter>
{
    public QueryQuarterValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.Filters.Since).Must(QuarterWindow.IsQuarter).When(q => q.Filters is not null).WithMessage(QuarterWindow.NotAQuarter);
    }
}

public sealed class QueryQuarterHandler(WorkspaceAccess access, IExploreReader reader, IQuarterReader quarters, TimeProvider clock)
    : IRequestHandler<QueryQuarter, QuarterReview>
{
    public async Task<QuarterReview> Handle(QueryQuarter request, CancellationToken cancellationToken)
    {
        await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var (window, criteria) = await QuarterWindow.ResolveAsync(request.Filters, reader, clock.GetUtcNow(), cancellationToken);
        var activity = await quarters.ActivityAsync(criteria, window, QueryQuarter.Take, cancellationToken);
        var newcomers = await quarters.NewcomersAsync(criteria, window, QueryQuarter.Take, cancellationToken);
        var labels = await reader.SubjectLabelsAsync([.. new[] { criteria.Subject, criteria.With }.OfType<string>()], cancellationToken);
        return QuarterReview.Of(window, activity, newcomers) with { Subjects = [.. labels.Values] };
    }
}

/// <summary>
/// A quarter up to today, and as many days of the quarter before. <see cref="BeforeThrough"/> is that quarter's end once
/// <see cref="Quarter"/> is over.
/// </summary>
public sealed record QuarterWindow(Quarter Quarter, DateOnly From, DateOnly Through, DateOnly BeforeFrom, DateOnly BeforeThrough)
{
    internal const string NotAQuarter = "Write the quarter as 2026q3.";

    internal static bool IsQuarter(string? since) => since is null || Quarter.Parse(since) is not null;

    public static QuarterWindow Of(Quarter quarter, DateOnly today)
    {
        var before = quarter.Before;
        if (today >= quarter.Last)
            return new QuarterWindow(quarter, quarter.First, quarter.Last, before.First, before.Last);
        var end = before.First.AddDays(today.DayNumber - quarter.First.DayNumber);
        return new QuarterWindow(quarter, quarter.First, today, before.First, end < before.Last ? end : before.Last);
    }

    internal static async Task<(QuarterWindow Window, ExploreCriteria Criteria)> ResolveAsync(ExploreFilters filters, IExploreReader reader, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var chosen = Quarter.Parse(filters.Since) ?? Quarter.Of(today);
        if (chosen.First > today)
            throw ExploreFilterException.For("since", $"{chosen.Label} hasn't begun.");
        var criteria = await ExploreFilterRules.ResolveAsync(filters with { Since = null, Kinds = null }, reader, today, cancellationToken);
        return (Of(chosen, today), criteria);
    }
}

/// <summary>
/// A quarter against the one before. While <see cref="Running"/>, both are as many days long. <see cref="WatchedSince"/> is the first day
/// Biostox saw a record change, before which it can't tell what stopped.
/// </summary>
public sealed record QuarterReview(string Quarter, string Label, DateOnly From, DateOnly Through, DateOnly BeforeFrom, DateOnly BeforeThrough, bool Running,
    DateOnly? WatchedSince, IReadOnlyList<QuarterCount> Counts, QuarterDollars Dollars, QuarterDollars DollarsBefore,
    IReadOnlyList<QuarterList> Lists, IReadOnlyList<QuarterNewcomers> Newcomers)
{
    /// <summary>The names of the filters' subject and of the second one, which each record names.</summary>
    public IReadOnlyList<string> Subjects { get; init; } = [];

    public static QuarterReview Of(QuarterWindow window, QuarterActivity activity, IReadOnlyList<QuarterNewcomers> newcomers) =>
        new(window.Quarter.ToString(), window.Quarter.Label, window.From, window.Through, window.BeforeFrom, window.BeforeThrough,
            window.Through < window.Quarter.Last, activity.WatchedSince, Tally(activity, window), Sums(activity, now: true), Sums(activity, now: false),
            activity.Lists, newcomers);

    private static List<QuarterCount> Tally(QuarterActivity activity, QuarterWindow window)
    {
        // What stopped is only known from the day Biostox first saw a study change.
        var watched = activity.WatchedSince <= window.BeforeFrom;
        QuarterCount Count(string id, string label, QuarterEvent what, string key = "") => new(id, label, Of(true, what, key),
            what == QuarterEvent.Stopped && !watched ? null : Of(false, what, key));
        int Of(bool now, QuarterEvent what, string key) =>
            activity.Tallies.FirstOrDefault(t => t.Now == now && t.What == what && t.Key == key)?.Count ?? 0;

        var kinds = RecordKinds.All.Where(k => k.Id != nameof(DevelopmentKind.ClinicalStudy))
            .Select(k => Count(k.Id, k.Label, QuarterEvent.New, Development.KindFacet + k.Id)).Where(c => c.Now > 0 || c.Before > 0);
        return
        [
            Count(nameof(DevelopmentKind.ClinicalStudy), "New clinical studies", QuarterEvent.New, Development.KindFacet + nameof(DevelopmentKind.ClinicalStudy)),
            .. StudyFilters.Phases.Select(p => Count(p.Id, p.Label, QuarterEvent.New, Development.StudyFacet + p.Id)),
            Count(nameof(QuarterEvent.Completed), "Reached their main completion date", QuarterEvent.Completed),
            Count(nameof(QuarterEvent.Results), "Posted results", QuarterEvent.Results),
            Count(nameof(QuarterEvent.Stopped), "Stopped early", QuarterEvent.Stopped),
            .. kinds
        ];
    }

    private static QuarterDollars Sums(QuarterActivity activity, bool now)
    {
        var awards = activity.Tallies.FirstOrDefault(t => t.Now == now && t.What == QuarterEvent.New && t.Key == Development.KindFacet + nameof(DevelopmentKind.ResearchAward));
        return awards is null ? new QuarterDollars(new FundingAmount(0, 0, null), new FundingAmount(0, 0, null)) : new QuarterDollars(awards.Nih, awards.Nsf);
    }
}

/// <summary>
/// One line of the table. <see cref="Id"/> is a record kind, a phase or one of <see cref="QuarterEvent"/>. <see cref="Before"/> is null when Biostox
/// can't know it.
/// </summary>
public sealed record QuarterCount(string Id, string Label, int Now, int? Before);

/// <summary>The new awards' dollars, which are never added up: NIH gives one year and NSF an estimate for the whole award.</summary>
public sealed record QuarterDollars(FundingAmount Nih, FundingAmount Nsf);

/// <summary>What can happen to a record in a quarter.</summary>
public enum QuarterEvent
{
    /// <summary>Its own date: first posted, awarded, approved or published.</summary>
    New,

    /// <summary>A study reached its main completion date, says its sponsor.</summary>
    Completed,

    /// <summary>A study's results were posted.</summary>
    Results,

    /// <summary>Biostox saw a study stop.</summary>
    Stopped
}

/// <summary>The lists beside the numbers, in the page's order.</summary>
public enum QuarterListKind { Approvals, Results, Completed, Stopped, Phase3 }

public sealed record QuarterList(QuarterListKind Kind, int Total, IReadOnlyList<QuarterItem> Items);

/// <param name="Date">As the source gives it: <c>2026-08</c> or <c>2026-08-31</c>.</param>
/// <param name="Organization">The study's sponsor or the approval's applicant.</param>
/// <param name="Phases">Study filters: <c>Phase2</c>, <c>Phase3</c>.</param>
/// <param name="WhyStopped">The registry's reason: source text.</param>
public sealed record QuarterItem(string Id, string Title, string Date, string? Organization, IReadOnlyList<string> Phases, string? WhyStopped);

/// <summary>The organizations or treatments whose first study among those filtered was posted in the quarter, most studies first.</summary>
public sealed record QuarterNewcomers(SubjectKind Kind, int Total, IReadOnlyList<QuarterNewcomer> Items);

public sealed record QuarterNewcomer(string Id, string Label, int Studies);

/// <summary>
/// The filtered records that one <see cref="What"/> of the quarter (<see cref="Now"/>) or of the one before counts, by <see cref="Key"/>: a facet
/// key of theirs, or empty for all of them. The awards among them have their dollars.
/// </summary>
public sealed record QuarterTally(bool Now, QuarterEvent What, string Key, int Count, FundingAmount Nih, FundingAmount Nsf);

public sealed record QuarterActivity(DateOnly? WatchedSince, IReadOnlyList<QuarterTally> Tallies, IReadOnlyList<QuarterList> Lists);

public interface IQuarterReader
{
    /// <param name="take">How many each list has at most.</param>
    Task<QuarterActivity> ActivityAsync(ExploreCriteria criteria, QuarterWindow window, int take, CancellationToken cancellationToken);

    Task<IReadOnlyList<QuarterNewcomers>> NewcomersAsync(ExploreCriteria criteria, QuarterWindow window, int take, CancellationToken cancellationToken);
}
