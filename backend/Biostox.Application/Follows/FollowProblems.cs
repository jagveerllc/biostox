using Biostox.Application.Common;
using Biostox.Domain.Follows;

namespace Biostox.Application.Follows;

/// <summary>400 <c>follow-target</c>: the structure, domain, subject, company, program, saved view or development to follow doesn't exist.</summary>
public sealed class FollowTargetException(string kind) : ProblemException(
    "follow-target",
    400,
    "Nothing to follow",
    kind == FollowKind.View ? "That saved view isn't in this workspace." : $"That {kind} isn't known.")
{
    public static FollowTargetException For(string kind) =>
        new(kind) { Extensions = new Dictionary<string, object?> { ["kind"] = kind } };
}

/// <summary>409 <c>follow-limit</c>: the list, the person's own or the team's, would have more than <see cref="Follow.MaxPerList"/> follows.</summary>
public sealed class FollowLimitException() : ProblemException(
    "follow-limit",
    409,
    "Too many follows",
    $"A list holds at most {Follow.MaxPerList} follows. Unfollow something first.")
{
    public static FollowLimitException Create() =>
        new() { Extensions = new Dictionary<string, object?> { ["max"] = Follow.MaxPerList } };
}

/// <summary>409 <c>view-name-taken</c>: another saved view in the workspace has this name (ignoring case).</summary>
public sealed class ViewNameTakenException() : ProblemException(
    "view-name-taken",
    409,
    "Name already used",
    "A saved view in this workspace already has that name.");

/// <summary>409 <c>view-limit</c>: the workspace already has <see cref="SavedView.MaxPerWorkspace"/> saved views.</summary>
public sealed class ViewLimitException() : ProblemException(
    "view-limit",
    409,
    "Too many saved views",
    $"A workspace can keep at most {SavedView.MaxPerWorkspace} saved views. Delete one first.")
{
    public static ViewLimitException Create() =>
        new() { Extensions = new Dictionary<string, object?> { ["max"] = SavedView.MaxPerWorkspace } };
}

/// <summary>409 <c>feed-limit</c>: the person already has <see cref="AlertFeed.MaxPerPerson"/> feeds in this workspace.</summary>
public sealed class FeedLimitException() : ProblemException(
    "feed-limit",
    409,
    "Too many feeds",
    $"You can have at most {AlertFeed.MaxPerPerson} feeds in a workspace. Revoke one first.")
{
    public static FeedLimitException Create() =>
        new() { Extensions = new Dictionary<string, object?> { ["max"] = AlertFeed.MaxPerPerson } };
}

/// <summary>400 <c>feed-target</c>: the saved view to make a feed of isn't in this workspace.</summary>
public sealed class FeedTargetException() : ProblemException(
    "feed-target",
    400,
    "No such saved view",
    "That saved view isn't in this workspace.");
