using System.Globalization;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Workspaces;
using Biostox.Domain.Follows;
using Biostox.Domain.Workspaces;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Channels;

namespace Biostox.Application.Follows;

/// <summary>
/// Writes a briefing for a workspace's channel (docs/workspaces.md "Briefings"): what New lists for the team's list in that time, or in a
/// Personal workspace for what its person follows, each line linked to its record. Titles are the sources' own text.
/// </summary>
public sealed class BriefingWriter(
    WorkspaceAccess access, IWorkspaceStore people, IFollowStore follows, IFeedReader reader, AlertContentReader content, AppInstance app)
{
    // Together what a post has room for.
    private const int MaxArrived = 10;
    private const int MaxChanged = 5;
    private const int MaxDue = 5;

    /// <summary>How far ahead the weekly one looks.</summary>
    private const int DueDays = 14;

    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    /// <returns>Null when nothing is new or due, nobody is left in the workspace, or its plan has no Biostox any more.</returns>
    /// <exception cref="AccountsUnavailableException">Accounts can't be asked now.</exception>
    public async Task<ChannelMessage?> WriteAsync(Guid workspaceId, BriefingRound round, CancellationToken ct)
    {
        if (await MemberAsync(workspaceId, ct) is not var (user, workspace, _, _))
            return null;
        var followed = await follows.FollowsAsync(workspace.Id, workspace.Kind == WorkspaceKind.Team ? null : user.Id, ct);
        var criteria = await NewFeed.CriteriaAsync(follows, workspace.Id, followed, round.From, ct) with { UpTo = round.At };
        var news = await content.ReadAsync(criteria, AlertContentReader.Labels(followed), MaxArrived, MaxChanged, ct);
        var (dates, due) = round.Weekly && followed.Count > 0 ? await DueAsync(workspace, criteria.Follows, round.Day, ct) : (0, []);
        if (news.IsEmpty && dates == 0)
            return null;

        var counts = new List<string>();
        if (!news.IsEmpty)
            counts.Add($"{(round.Weekly ? "Last week" : $"Since {round.From.ToString("dddd", En)}")}: {DigestWriter.Count(MaxChanged, news)}");
        if (dates > 0)
            counts.Add($"Due in the next two weeks: {dates.ToString("N0", En)}");
        return new ChannelMessage(round.Weekly ? BriefingEvents.Mondays : BriefingEvents.Weekdays, string.Join(". ", counts))
        {
            Url = Page(workspace, "new"),
            Place = $"{AlertText.OneLine(workspace.Name, 120)} · Biostox",
            Items =
            [
                .. news.Arrived.Select(entry => Line(entry.Id, entry.Heading, $"{AlertText.KindLabel(entry.Kind)}{(entry.Publisher.Length == 0 ? "" : $" · {entry.Publisher}")}")),
                .. news.Changed.Select(entry => Line(entry.Id, entry.Heading, string.Join("; ", entry.Lines.Select(line => $"{line.Label}: {line.Before} → {line.After}")))),
                .. due
            ],
            Item = new { workspace = workspace.Slug, from = round.From, to = round.At }
        };

        ChannelItem Line(string id, string text, string detail) => new(text, Record(workspace, id), detail);
    }

    /// <summary>
    /// Somebody who can open the workspace now, which Accounts knows. It is null when nobody can, or when the plan has no Biostox.
    /// </summary>
    private async Task<WorkspaceCaller?> MemberAsync(Guid workspaceId, CancellationToken ct)
    {
        foreach (var member in await people.MemberIdsAsync(workspaceId, ct))
        {
            try
            {
                return await access.RequireNowAsync(member, workspaceId, ct);
            }
            catch (ProductNotIncludedException)
            {
                return null;
            }
            catch (RuleException ex) when (ex.Status == 404)
            {
                // They left. The next one may still be there.
            }
        }
        return null;
    }

    /// <summary>The FDA's dates first, then the studies that are to reach their primary completion, each the soonest first.</summary>
    private async Task<(int Total, IReadOnlyList<ChannelItem> Lines)> DueAsync(Workspace workspace, IReadOnlyList<FeedFollow> followed, DateOnly today,
        CancellationToken ct)
    {
        var total = 0;
        var lines = new List<ChannelItem>();
        foreach (var list in new[] { ReadoutList.FdaDates, ReadoutList.Upcoming })
        {
            var page = await reader.ReadoutsAsync(new ReadoutQuery(list, today, today.AddDays(DueDays), ExploreCriteria.All, followed, MaxDue), ct);
            total += page.Total;
            lines.AddRange(page.Rows.Select(row => Line(GetReadoutsHandler.View(list, row, new Dictionary<Guid, string>()))));
        }
        return (total, [.. lines.Take(MaxDue)]);

        ChannelItem Line(ReadoutView date) => date switch
        {
            { FdaDate: { } fda } => new(fda.Title, Record(workspace, fda.Id),
                $"{(fda.Event == FdaDates.Meeting ? "FDA meeting" : "FDA decision by")} {AlertText.ChangeValue("dueDate", fda.Due)}"),
            { Study: { } study } => new(study.Title, Record(workspace, study.Id),
                $"Due {AlertText.ChangeValue("dueDate", study.PrimaryCompletionDate ?? study.CompletionDate)}{(study.Phases.Count == 0 ? "" : $" · {AlertText.ChangeValue("phases", string.Join(", ", study.Phases))}")}"),
            _ => throw new InvalidOperationException("A date is of a study or of the FDA.")
        };
    }

    /// <summary>What a member says in the next one, for the top of the message.</summary>
    public async Task<string?> CommentAsync(Briefing briefing, CancellationToken ct) =>
        briefing is not { Comment: { } text, CommentBy: { } by } ? null
        : (await people.NamesAsync([by], ct)).TryGetValue(by, out var name) ? $"{name}: {text}" : text;

    private string Record(Workspace workspace, string id) => Page(workspace, $"d/{Uri.EscapeDataString(id)}");

    private string Page(Workspace workspace, string page) => $"{app.PublicUrl}/w/{Uri.EscapeDataString(workspace.Slug)}/{page}";
}
