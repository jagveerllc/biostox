using System.Globalization;
using Biostox.Application.Workspaces;
using Biostox.Domain.Workspaces;
using Jagveer.Platform.Contracts.Accounts;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Email;

namespace Biostox.Application.Follows;

/// <summary>
/// The summary that a person asked for in Accounts (docs/workspaces.md "Email summaries"): what New lists for their follows and their
/// teams' in that time, in every workspace they can open. Titles and summaries are the sources' own words, and plain text.
/// </summary>
public sealed class DigestWriter(WorkspaceAccess access, IFollowStore follows, AlertContentReader content, AppInstance app) : IDigestWriter
{
    /// <summary>The most a summary lists. Its workspaces share it.</summary>
    public const int MaxArrived = 20;
    public const int MaxChanged = 10;
    private const int MaxRecordSummary = 280;

    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public async Task<Digest?> WriteAsync(string sub, DigestWindow window, CancellationToken ct)
    {
        var parts = new List<(Workspace Workspace, AlertContent News)>();
        foreach (var (user, workspace, _, _) in await access.ReadableNowAsync(sub, ct))
        {
            var followed = await follows.FollowsAsync(workspace.Id, user.Id, ct);
            var criteria = await NewFeed.CriteriaAsync(follows, workspace.Id, followed, window.From, ct) with { UpTo = window.To };
            var news = await content.ReadAsync(criteria, AlertContentReader.Labels(followed), MaxArrived, MaxChanged, ct);
            if (!news.IsEmpty)
                parts.Add((workspace, news));
        }
        if (parts.Count == 0)
            return null;

        var total = Count(MaxChanged, [.. parts.Select(part => part.News)]);
        if (parts is [var (only, listed)])
            return new Digest($"{total} in {AlertText.OneLine(only.Name, 80)}")
            {
                Intro = $"This is new in what you{(only.Kind == WorkspaceKind.Team ? " and your team" : "")} follow. Titles and summaries are the sources' own text.",
                Items = Items(only, listed, 1),
                Action = new EmailAction("Open New", Page(only, "new"))
            };
        return new Digest($"{total} in {parts.Count} workspaces")
        {
            Intro = "This is new in what you follow, one workspace after the other. Titles and summaries are the sources' own text.",
            Items = [.. parts.SelectMany(part => Items(part.Workspace, part.News, parts.Count)
                .Prepend(new EmailItem(AlertText.OneLine(part.Workspace.Name, 200), Count(MaxChanged, part.News), Page(part.Workspace, "new"))))]
        };
    }

    private List<EmailItem> Items(Workspace workspace, AlertContent news, int workspaces) =>
        [.. news.Arrived.Take(Math.Max(1, MaxArrived / workspaces)).Concat(news.Changed.Take(Math.Max(1, MaxChanged / workspaces))).Select(entry =>
            new EmailItem(entry.Heading, string.Join("\n", entry.Details(MaxRecordSummary)), Page(workspace, $"d/{Uri.EscapeDataString(entry.Id)}")))];

    private string Page(Workspace workspace, string page) => $"{app.PublicUrl}/w/{Uri.EscapeDataString(workspace.Slug)}/{page}";

    /// <summary>Such as "12 new records and 1 record changed". A plus means that there may be more.</summary>
    /// <param name="maxChanged">How many changed records were asked for.</param>
    internal static string Count(int maxChanged, params AlertContent[] news)
    {
        var (arrived, changed) = (news.Sum(n => n.ArrivedCount), news.Sum(n => n.Changed.Count));
        var counts = new List<string>();
        if (arrived > 0)
            counts.Add(Count(arrived, news.Any(n => n.ArrivedCountCapped), "new record", "new records"));
        if (changed > 0)
            counts.Add(Count(changed, news.Any(n => n.Changed.Count == maxChanged), "record changed", "records changed"));
        return string.Join(" and ", counts);
    }

    private static string Count(int count, bool more, string one, string many) =>
        $"{count.ToString("N0", En)}{(more ? "+" : "")} {(count == 1 ? one : many)}";
}
