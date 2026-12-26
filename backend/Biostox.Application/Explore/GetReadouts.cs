using Biostox.Application.Workspaces;
using Biostox.Application.Follows;
using Biostox.Application.Markets;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Explore;

/// <summary>
/// Readouts: the clinical studies, or the FDA's dates, of one <see cref="ReadoutList"/> in a window of <see cref="Days"/> days, ahead for what
/// is to come and back from today for the others. Within Explore's <see cref="Filters"/> (not its time window or kinds)
/// and, with <see cref="Following"/>, only what matches one of the caller's follows here or that they watch. Dates
/// are as the registry last gave them, often estimates.
/// </summary>
public sealed record GetReadouts(string Sub, string Slug, ExploreFilters Filters, bool Following = false,
    ReadoutList List = ReadoutList.Upcoming,
    int Days = GetReadouts.DefaultDays, string? Cursor = null, int? Limit = null) : IRequest<ReadoutsResult>
{
    public const int DefaultDays = 90;
    public const int MaxDays = 366;
}

public sealed class GetReadoutsValidator : AbstractValidator<GetReadouts>
{
    public GetReadoutsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Filters).NotNull().SetValidator(new ExploreFiltersValidator());
        RuleFor(q => q.List).IsInEnum();
        RuleFor(q => q.Days).InclusiveBetween(1, GetReadouts.MaxDays);
    }
}

/// <summary>
/// A page of the <see cref="Total"/> readouts from <see cref="From"/> to <see cref="Until"/>, one of which is today (UTC). With <see cref="Following"/>, <see cref="FollowCount"/> is how many follows were matched (0: the
/// caller follows nothing here, so there is nothing to show).
/// </summary>
public sealed record ReadoutsResult(DateOnly From, DateOnly Until, bool Following, int? FollowCount, int Total,
    IReadOnlyList<ReadoutView> Items, string? NextCursor);

/// <summary>
/// A study due to read out, or in <see cref="ReadoutList.FdaDates"/> a date of the FDA's: as company pages show it, the companies it names (market symbols), and the
/// labels of the caller's follows it matches (with <see cref="GetReadouts.Following"/> only; a watched study's own
/// follow is <see cref="GetReadoutsHandler.WatchingLabel"/>). <see cref="StoppedAt"/>, in <see cref="ReadoutList.Stopped"/>
/// only, is when Biostox saw that it had stopped.
/// </summary>
public sealed record ReadoutView(PipelineStudyView? Study, FdaDateView? FdaDate, IReadOnlyList<string> Companies, IReadOnlyList<string> Following, DateTimeOffset? StoppedAt);

public sealed class GetReadoutsHandler(WorkspaceAccess access, IExploreReader explore, IFollowStore store, IFeedReader feed, TimeProvider clock)
    : IRequestHandler<GetReadouts, ReadoutsResult>
{
    /// <summary>The label a watched study's own follow has among the follows it matches.</summary>
    public const string WatchingLabel = "Watching";

    public async Task<ReadoutsResult> Handle(GetReadouts request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var (from, until) = request.List is ReadoutList.Upcoming or ReadoutList.FdaDates ? (today, today.AddDays(request.Days)) : (today.AddDays(-request.Days), today);
        var filters = await ExploreFilterRules.ResolveAsync(request.Filters, explore, today, cancellationToken);

        IReadOnlyList<FeedFollow>? follows = null;
        IReadOnlyDictionary<Guid, string> labels = new Dictionary<Guid, string>();
        if (request.Following)
        {
            var mine = await store.FollowsAsync(caller.Workspace.Id, caller.User.Id, cancellationToken);
            follows = (await NewFeed.CriteriaAsync(store, caller.Workspace.Id, mine, now, cancellationToken)).Follows;
            if (follows.Count == 0)
                return new ReadoutsResult(from, until, true, 0, 0, [], null);
            labels = Labels(mine);
        }

        var page = await feed.ReadoutsAsync(
            new ReadoutQuery(request.List, from, until, filters, follows, request.Limit, request.Cursor), cancellationToken);
        return new ReadoutsResult(from, until, request.Following, follows?.Count, page.Total,
            page.Rows.Select(r => View(request.List, r, labels)).ToList(), page.NextCursor);
    }

    /// <summary>What each follow is called on a study that matches it. A watched study is the row itself: say so rather than repeat its title.</summary>
    public static IReadOnlyDictionary<Guid, string> Labels(IEnumerable<Follow> follows) =>
        follows.ToDictionary(f => f.Id, f => f.TargetKind == FollowKind.Development ? WatchingLabel : f.Label);

    public static ReadoutView View(ReadoutList list, ReadoutRow row, IReadOnlyDictionary<Guid, string> labels) => new(
        list == ReadoutList.FdaDates ? null : PipelineStudies.View(row.Record),
        list == ReadoutList.FdaDates ? FdaDateView.Of(row.Record) : null,
        row.Companies,
        row.FollowIds.Distinct().Select(id => labels.GetValueOrDefault(id)).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList(),
        row.StoppedAt);
}
