using Jagveer.Platform.Contracts;
using MediatR;

namespace Biostox.Application.Assistant;

/// <summary>One of the person's turns in the route's workspace (404 otherwise, also for another member's).</summary>
public sealed record GetAssistantRun(string Sub, string Slug, Guid RunId) : IRequest<AssistantRunView>;

public sealed class GetAssistantRunHandler(AssistantAccess access) : IRequestHandler<GetAssistantRun, AssistantRunView>
{
    public async Task<AssistantRunView> Handle(GetAssistantRun request, CancellationToken cancellationToken) =>
        AssistantRunView.From(await access.RunAsync(request.Sub, request.Slug, request.RunId, cancellationToken));
}

/// <summary>
/// Stops one of the person's running turns; a finished one is left as it is. Returns the turn. What it used so far is
/// metered by the runner.
/// </summary>
public sealed record CancelAssistantRun(string Sub, string Slug, Guid RunId) : IRequest<AssistantRunView>;

public sealed class CancelAssistantRunHandler(AssistantAccess access, IAssistantStore store, AssistantQueue queue, TimeProvider clock)
    : IRequestHandler<CancelAssistantRun, AssistantRunView>
{
    public async Task<AssistantRunView> Handle(CancelAssistantRun request, CancellationToken cancellationToken)
    {
        var view = await access.RunAsync(request.Sub, request.Slug, request.RunId, cancellationToken);
        for (var attempt = 1; ; attempt++)
        {
            var run = await store.GetRunAsync(view.Id, cancellationToken) ?? throw new RuleException(404, "Assistant turn not found.");
            if (!run.Cancel(clock.GetUtcNow()))
                break;
            try
            {
                await store.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (AssistantConflictException) when (attempt < 3)
            {
                // The turn saved a step meanwhile: cancel what is there now.
            }
        }
        // Stops it now when it runs in this process; elsewhere it stops at its next step.
        queue.Cancel(view.Id);
        return AssistantRunView.From(await store.ReadRunAsync(view.Id, cancellationToken) ?? view);
    }
}

/// <summary>The person's threads in the workspace, most recently asked first.</summary>
public sealed record ListAssistantThreads(string Sub, string Slug, string? Cursor, int? Limit) : IRequest<ListPage<AssistantThreadView>>;

public sealed class ListAssistantThreadsHandler(AssistantAccess access, IAssistantStore store)
    : IRequestHandler<ListAssistantThreads, ListPage<AssistantThreadView>>
{
    public async Task<ListPage<AssistantThreadView>> Handle(ListAssistantThreads request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var page = await store.ListThreadsAsync(caller.Workspace.Id, caller.User.Id, request.Cursor, request.Limit, cancellationToken);
        return page.Select(AssistantThreadView.From);
    }
}

/// <summary>One of the person's threads with its last 50 turns, oldest first (404 for anyone else's).</summary>
public sealed record GetAssistantThread(string Sub, string Slug, Guid ThreadId) : IRequest<AssistantThreadDetail>;

public sealed class GetAssistantThreadHandler(AssistantAccess access, IAssistantStore store) : IRequestHandler<GetAssistantThread, AssistantThreadDetail>
{
    public async Task<AssistantThreadDetail> Handle(GetAssistantThread request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        var thread = await store.GetThreadAsync(caller.Workspace.Id, caller.User.Id, request.ThreadId, cancellationToken)
                     ?? throw new RuleException(404, "Assistant thread not found.");
        var runs = await store.ListRunsAsync(thread.Id, AssistantOptions.ThreadTurns, cancellationToken);
        return new AssistantThreadDetail(thread.Id, thread.Title, thread.CreatedAt, thread.UpdatedAt, runs.Select(AssistantRunView.From).ToList());
    }
}
