using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Assistant;
using Biostox.Domain.Workspaces;

namespace Biostox.Application.Assistant;

/// <summary>A turn as the panel shows it: the question, its steps, and its answer or why it failed.</summary>
public sealed record AssistantRunView(
    Guid Id,
    Guid ThreadId,
    AssistantRunStatus Status,
    string Question,
    AssistantContext Context,
    string? Answer,
    IReadOnlyList<AssistantCitation> Citations,
    int Steps,
    IReadOnlyList<AssistantStepEntry> StepLog,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt)
{
    public static AssistantRunView From(AssistantRun run) => new(
        run.Id, run.ThreadId, run.Status, run.Question, run.Context, run.Answer, run.Citations, run.Steps, run.StepLog, run.Error,
        run.CreatedAt, run.CompletedAt);
}

/// <summary>A thread in the list: its title (the first question) and when it was last asked in.</summary>
public sealed record AssistantThreadView(Guid Id, string Title, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public static AssistantThreadView From(AssistantThread thread) => new(thread.Id, thread.Title, thread.CreatedAt, thread.UpdatedAt);
}

/// <summary>A thread with its turns, oldest first.</summary>
public sealed record AssistantThreadDetail(Guid Id, string Title, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, IReadOnlyList<AssistantRunView> Turns);

/// <summary><c>POST …/assistant/turns</c>: the run that answers, and the thread it belongs to.</summary>
public sealed record AssistantTurnStarted(Guid RunId, Guid ThreadId);

/// <summary>
/// The checks the assistant's reads start with: the caller can read the workspace (404 otherwise), the workspace
/// includes the product, and a run or thread is the caller's own in this workspace (404 otherwise, for another
/// member's too).
/// </summary>
public sealed class AssistantAccess(WorkspaceAccess workspaces, IAssistantStore store)
{
    public Task<WorkspaceCaller> RequireAsync(string sub, string slug, CancellationToken cancellationToken) =>
        workspaces.RequireAsync(sub, slug, cancellationToken);

    public async Task<AssistantRun> RunAsync(string sub, string slug, Guid runId, CancellationToken cancellationToken)
    {
        var caller = await RequireAsync(sub, slug, cancellationToken);
        var run = await store.ReadRunAsync(runId, cancellationToken);
        if (run is null || run.UserId != caller.User.Id || run.WorkspaceId != caller.Workspace.Id)
            throw new RuleException(404, "Assistant turn not found.");
        return run;
    }
}
