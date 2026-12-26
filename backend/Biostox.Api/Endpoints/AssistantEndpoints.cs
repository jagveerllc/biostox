using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Biostox.Application.Assistant;
using Biostox.Domain.Assistant;
using Jagveer.Platform.Contracts;
using Jagveer.Platform.Runtime;
using Jagveer.Platform.Runtime.Problems;
using Jagveer.Platform.Runtime.RateLimits;
using MediatR;

namespace Biostox.Api.Endpoints;

/// <summary>
/// The assistant under <c>/api/workspaces/{slug}/assistant</c>: ask (202 with the run and its thread),
/// read a turn, follow it as server-sent events, stop it, and list or open the person's threads. Turns and threads are
/// only their person's: anyone else gets 404.
/// </summary>
public static class AssistantEndpoints
{
    /// <summary>How often a stream reads its turn (a turn may run in another API process).</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(300);

    public static void MapAssistantEndpoints(this RouteGroupBuilder workspace)
    {
        var assistant = workspace.MapGroup("/assistant").WithTags("Assistant");
        assistant.MapPost("/turns", StartTurn).WithName("StartAssistantTurn").Produces<AssistantTurnStarted>(StatusCodes.Status202Accepted);
        assistant.MapGet("/runs/{runId:guid}", GetRun).WithName("GetAssistantRun").Produces<AssistantRunView>();
        assistant.MapGet("/runs/{runId:guid}/stream", StreamRun).WithName("StreamAssistantRun")
            .Limit("assistant-streams", perMinute: 60, atOnce: 3);
        assistant.MapPost("/runs/{runId:guid}/cancel", CancelRun).WithName("CancelAssistantRun").Produces<AssistantRunView>();
        assistant.MapGet("/threads", ListThreads).WithName("ListAssistantThreads").Produces<ListPage<AssistantThreadView>>();
        assistant.MapGet("/threads/{threadId:guid}", GetThread).WithName("GetAssistantThread").Produces<AssistantThreadDetail>();
    }

    /// <param name="Model">An offered model's id (<c>ai.models</c> in <c>/api/config</c>); null is the default.</param>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record AssistantTurnRequest(string? Question, AssistantContext? Context, Guid? ThreadId, string? Model = null);

    private static async Task<IResult> StartTurn(string slug, AssistantTurnRequest request, ClaimsPrincipal user, IMediator mediator, CancellationToken ct)
    {
        var started = await mediator.Send(new StartAssistantTurn(user.Sub(), slug, request.Question ?? "", request.Context, request.ThreadId, request.Model), ct);
        return Results.Accepted($"/api/workspaces/{Uri.EscapeDataString(slug)}/assistant/runs/{started.RunId}", started);
    }

    private static async Task<IResult> GetRun(string slug, Guid runId, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetAssistantRun(user.Sub(), slug, runId), ct));

    private static async Task<IResult> CancelRun(string slug, Guid runId, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new CancelAssistantRun(user.Sub(), slug, runId), ct));

    private static async Task<IResult> ListThreads(string slug, string? cursor, int? limit, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new ListAssistantThreads(user.Sub(), slug, cursor, limit), ct));

    private static async Task<IResult> GetThread(string slug, Guid threadId, ClaimsPrincipal user, IMediator mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetAssistantThread(user.Sub(), slug, threadId), ct));

    private static async Task<IResult> StreamRun(
        string slug, Guid runId, ClaimsPrincipal user, IMediator mediator, IAssistantStore store, CancellationToken ct)
    {
        // 404 for someone else's turn.
        await mediator.Send(new GetAssistantRun(user.Sub(), slug, runId), ct);
        return new EventStream(EventsAsync(runId, store, ct));
    }

    /// <summary>
    /// The turn from its start: <c>step {tool, label}</c> for each tool step, then <c>answer {text, citations}</c> or
    /// <c>failed {message}</c>, and <c>done {status}</c>. It ends because <see cref="AssistantQueue"/> ends every turn.
    /// </summary>
    private static async IAsyncEnumerable<StreamEvent> EventsAsync(Guid runId, IAssistantStore store, [EnumeratorCancellation] CancellationToken ct)
    {
        var steps = 0;
        while (true)
        {
            var run = await store.ReadRunAsync(runId, ct) ?? throw new RuleException(404, "This turn isn't available any more.");
            for (; steps < run.StepLog.Count; steps++)
                yield return new StreamEvent("step", new { tool = run.StepLog[steps].Tool, label = run.StepLog[steps].Label });
            if (run.IsFinished)
            {
                if (run.Status == AssistantRunStatus.Succeeded)
                    yield return new StreamEvent("answer", new { text = run.Answer ?? "", citations = run.Citations });
                else if (run.Status == AssistantRunStatus.Failed)
                    yield return new StreamEvent("failed", new { message = run.Error ?? AssistantRunner.GenericMessage });
                yield return new StreamEvent("done", new { status = run.Status });
                yield break;
            }
            await Task.Delay(PollInterval, ct);
        }
    }
}
