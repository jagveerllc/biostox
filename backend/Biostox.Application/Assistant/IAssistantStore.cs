using Biostox.Domain.Assistant;
using Jagveer.Platform.Contracts;

namespace Biostox.Application.Assistant;

/// <summary>
/// Assistant threads and runs (Intelligence context). Reads that a person makes name the workspace and the person,
/// so a row is only ever found through its own; access checks are the handlers'.
/// </summary>
public interface IAssistantStore
{
    /// <summary>The run, tracked (the runner changes it), or null.</summary>
    Task<AssistantRun?> GetRunAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The run as stored now, not tracked (a stream's or a cancel's view), or null.</summary>
    Task<AssistantRun?> ReadRunAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The person's thread in the workspace, tracked, or null.</summary>
    Task<AssistantThread?> GetThreadAsync(Guid workspaceId, Guid userId, Guid threadId, CancellationToken cancellationToken);

    /// <summary>The person's threads in the workspace, most recently asked first.</summary>
    Task<ListPage<AssistantThread>> ListThreadsAsync(Guid workspaceId, Guid userId, string? cursor, int? limit, CancellationToken cancellationToken);

    /// <summary>The thread's last <paramref name="take"/> runs, oldest first.</summary>
    Task<IReadOnlyList<AssistantRun>> ListRunsAsync(Guid threadId, int take, CancellationToken cancellationToken);

    /// <summary>The thread's last <paramref name="take"/> answered runs before <paramref name="before"/>, oldest first.</summary>
    Task<IReadOnlyList<AssistantRun>> EarlierAnsweredAsync(Guid threadId, DateTimeOffset before, int take, CancellationToken cancellationToken);

    void Add(AssistantThread thread);

    void Add(AssistantRun run);

    /// <summary>Runs the person started since <paramref name="since"/>, in any workspace.</summary>
    Task<int> CountStartedSinceAsync(Guid userId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Whether the person has a run still Running that started after <paramref name="since"/>, in any workspace.</summary>
    Task<bool> HasRunningAsync(Guid userId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Model calls the workspace's runs started since <paramref name="since"/> made (or were about to make).</summary>
    Task<int> ModelCallsSinceAsync(Guid workspaceId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>The workspace's turns asked since <paramref name="since"/> that failed after calling the model.</summary>
    Task<int> CountFailedSinceAsync(Guid workspaceId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Marks runs still Running that started before <paramref name="startedBefore"/> as Failed; how many.</summary>
    Task<int> FailStaleAsync(DateTimeOffset startedBefore, string message, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes runs asked before <paramref name="before"/>, and threads last asked in before it; how many rows.
    /// </summary>
    Task<int> PruneAsync(DateTimeOffset before, CancellationToken cancellationToken);

    /// <summary>Check quotas under database locks, then persist the new run or count the next call in the same transaction.</summary>
    Task SaveWithinQuotaAsync(AssistantRun run, bool starting, Func<Task> check, CancellationToken cancellationToken);

    /// <exception cref="AssistantConflictException">The run changed meanwhile (a cancel); it is reloaded as it is now.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>A run was saved by someone else meanwhile (a cancel, or the stale clean-up).</summary>
public sealed class AssistantConflictException() : Exception("The assistant run changed meanwhile.");
