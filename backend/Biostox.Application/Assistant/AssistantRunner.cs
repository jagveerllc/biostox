using Biostox.Application.Common;
using Biostox.Application.Explore;
using Biostox.Application.Tools;
using Biostox.Application.Workspaces;
using Biostox.Domain.Assistant;
using Biostox.Domain.Users;
using Biostox.Domain.Workspaces;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Ai;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biostox.Application.Assistant;

/// <summary>
/// Runs one turn in the API process: the person's read tools, the loop, and each model call metered.
/// <list type="bullet">
/// <item><b>Access, again.</b> The person must still be a Member or above, the workspace must still include the product
/// and the <c>ai</c> feature: the queue may start a turn a little after it was asked.</item>
/// <item><b>Model.</b> The one the person chose when asking, kept on the run; a model no longer offered here falls back
/// to <c>Ai:Model</c>. The run records the model that ran.</item>
/// <item><b>Metering</b> (<see cref="MeteredModel"/>). The first model call reserves <c>ai_tokens</c> for the turn (its
/// prompt budget and one full reply, each at its weight) as <c>assistant-run:{id}</c>. Every call is counted on the run
/// under the workspace's daily cap before it is sent, and what the provider reported (else an estimate from the text)
/// is added up at the model's weights (<see cref="AiModel.Weigh"/>). When the turn ends, an answer, a partial
/// answer or a cancel commits the total. A failed turn releases it, up to
/// <see cref="AssistantOptions.FreeFailedTurnsPerDay"/> a day in a workspace. Attributed to the person asking.</item>
/// <item><b>Ends.</b> Within <see cref="AssistantOptions.MaxDuration"/> of the question; a cancel stops it at once in this
/// process and at its next step elsewhere. A turn that can't finish answers with the records it had found; one that
/// found none fails with a message for the person, never internals.</item>
/// </list>
/// </summary>
public sealed class AssistantRunner(
    IAssistantStore store,
    WorkspaceAccess access,
    Purchases purchases,
    IToolRegistry registry,
    IAiClient ai,
    IUsageMeter usage,
    IOptions<AiOptions> aiOptions,
    AiModels models,
    IOptions<AssistantOptions> options,
    TimeProvider clock,
    ILogger<AssistantRunner> logger)
{
    public const string TooLongMessage = "The assistant took too long and stopped. Try a narrower question.";
    public const string StoppedMessage = "The assistant stopped before it finished. Try again.";
    public const string BusyMessage = "The assistant was too busy to answer in time. Try again.";
    public const string ProviderMessage = "The AI provider couldn't be reached or returned an error. Try again.";
    public const string GenericMessage = "Something went wrong. Try again.";

    // For the metered model.
    private IAssistantStore Store => store;
    private IAiClient Ai => ai;
    private IUsageMeter Usage => usage;
    private AssistantOptions Options => options.Value;
    private TimeProvider Clock => clock;

    /// <param name="cancel">The person's cancel, in this process.</param>
    /// <param name="stopping">The process stopping.</param>
    public async Task RunAsync(AssistantStart start, CancellationToken cancel, CancellationToken stopping)
    {
        var run = await store.GetRunAsync(start.RunId, CancellationToken.None);
        if (run is null || run.IsFinished)
            return;
        var remaining = run.CreatedAt + AssistantOptions.MaxDuration - clock.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            run.Fail(BusyMessage, clock.GetUtcNow());
            await TrySaveAsync(run);
            return;
        }
        using var deadline = new CancellationTokenSource(remaining, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, deadline.Token, stopping);
        Turn? turn = null;
        try
        {
            turn = await PrepareAsync(run, linked.Token);
            var result = await turn.Loop.RunAsync(turn.Question, linked.Token);
            run.Succeed(result.Answer, result.Citations, clock.GetUtcNow());
        }
        catch (OperationCanceledException) when (run.IsFinished)
        {
            // Cancelled (or failed as stale) elsewhere: the row says so already.
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            run.Cancel(clock.GetUtcNow());
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            Unfinished(run, turn, TooLongMessage);
        }
        catch (OperationCanceledException)
        {
            run.Fail(StoppedMessage, clock.GetUtcNow());
        }
        catch (Exception ex)
        {
            if (ex is AssistantFailedException or ProblemException)
                logger.LogInformation("Assistant turn {RunId} failed: {Reason}", run.Id, ex.GetType().Name);
            else
                logger.LogError(ex, "Assistant turn {RunId} failed", run.Id);
            if (ex is AssistantFailedException or HttpRequestException or TimeoutException)
                Unfinished(run, turn, Describe(ex));
            else
                run.Fail(Describe(ex), clock.GetUtcNow());
        }
        // Before the answer shows, so the person's usage is already up to date when it does.
        if (turn is not null)
            await turn.Model.SettleAsync(await IsChargedAsync(run));
        await TrySaveAsync(run);
        logger.LogInformation("Assistant turn {RunId}: {Status} after {Steps} steps and {Calls} model calls",
            run.Id, run.Status, run.Steps, run.ModelCalls);
    }

    private sealed record Turn(AssistantLoop Loop, AssistantQuestion Question, MeteredModel Model);

    /// <summary>Ends a turn that couldn't finish: with the records its steps found, else as failed.</summary>
    private void Unfinished(AssistantRun run, Turn? turn, string message)
    {
        if (run.Steps > 0 && turn?.Loop.WhatItFound(message) is { } found)
            run.Succeed(found.Answer, found.Citations, clock.GetUtcNow());
        else
            run.Fail(message, clock.GetUtcNow());
    }

    /// <summary>A failed turn is free, until the workspace has had its free ones today.</summary>
    private async Task<bool> IsChargedAsync(AssistantRun run) => run.Status != AssistantRunStatus.Failed
        || await store.CountFailedSinceAsync(run.WorkspaceId, StartAssistantTurnHandler.Today(clock.GetUtcNow()), CancellationToken.None)
            >= AssistantOptions.FreeFailedTurnsPerDay;

    /// <summary>Checks access again and sets the turn up; nothing is sent or held yet.</summary>
    private async Task<Turn> PrepareAsync(AssistantRun run, CancellationToken ct)
    {
        var caller = await access.RequireNowAsync(run.UserId, run.WorkspaceId, ct);
        var (user, workspace) = (caller.User, caller.Workspace);
        if (!caller.Role.Allows(WorkspacePermission.EditContent))
            throw new RuleException(403, StartAssistantTurnHandler.ViewerMessage);
        caller.Plan.RequireAi();
        await purchases.RequireAsync(StartAssistantTurn.Part, user.Sub, ct);

        var model = models.Find(run.ModelName) ?? models.Default;
        run.RecordModel(aiOptions.Value.Provider.ToString().ToLowerInvariant(), model.Id);

        var earlier = await store.EarlierAnsweredAsync(run.ThreadId, run.CreatedAt, AssistantOptions.MaxEarlierTurns, ct);
        var question = new AssistantQuestion(run.Question, earlier.Select(t => new AssistantEarlierTurn(t.Question, t.Answer ?? "")).ToList(), run.Context);
        var tools = new AssistantTools(registry,
            new ToolCaller(user.Sub, user.Id, workspace.Id, workspace.Slug, ToolScope.Read, ToolClient.Assistant, null));
        var metered = new MeteredModel(this, run, workspace, user, model);
        return new Turn(new AssistantLoop(metered, tools, new Observer(this, run), AssistantLimits.Default), question, metered);
    }

    /// <summary>What the person reads when a turn fails: the message of a refusal meant for them, else a general one.</summary>
    internal static string Describe(Exception ex) => ex switch
    {
        AssistantFailedException failed => failed.Message,
        ProblemException problem => problem.Message,
        HttpRequestException or TimeoutException => ProviderMessage,
        _ => GenericMessage
    };

    /// <summary>Saves the run; a cancel (or the stale clean-up) saved meanwhile stops the turn.</summary>
    private async Task SaveAsync(AssistantRun run)
    {
        try
        {
            await store.SaveChangesAsync(CancellationToken.None);
        }
        catch (AssistantConflictException) when (run.IsFinished)
        {
            throw new OperationCanceledException("The assistant turn was stopped.");
        }
    }

    private async Task TrySaveAsync(AssistantRun run)
    {
        try
        {
            await store.SaveChangesAsync(CancellationToken.None);
        }
        catch (AssistantConflictException)
        {
            // Cancelled at the same moment: the cancel stands.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't save assistant turn {RunId}", run.Id);
        }
    }

    private sealed class Observer(AssistantRunner runner, AssistantRun run) : IAssistantObserver
    {
        public async Task StepAsync(string tool, string label, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            run.RecordStep(tool, label);
            await runner.SaveAsync(run);
        }
    }

    /// <summary>The turn's model calls under one reservation, which ends in one commit or one release.</summary>
    private sealed class MeteredModel(AssistantRunner runner, AssistantRun run, Workspace workspace, User user, AiModel model) : IAssistantModel
    {
        /// <summary>The meter's name in Accounts, which prices it.</summary>
        private const string Meter = "ai_tokens";

        private UsageHold? _hold;
        private long _used;

        public async Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
        {
            // Without usage left (402), or an answer from Accounts (503), the turn stops before its first call.
            _hold ??= await runner.Usage.ReserveAsync(workspace.ExternalId, user.Sub, Meter,
                model.Reserve(AssistantOptions.MaxPromptTokens, AssistantOptions.HeldOutputTokens), $"assistant-run:{run.Id}", cancellationToken);
            try
            {
                await runner.Store.SaveWithinQuotaAsync(run, starting: false,
                    () => StartAssistantTurnHandler.RequireBelowDailyCapAsync(runner.Store, runner.Options, workspace.Id, runner.Clock.GetUtcNow(), cancellationToken),
                    cancellationToken);
            }
            catch (AssistantConflictException) when (run.IsFinished)
            {
                throw new OperationCanceledException("The assistant turn was stopped.");
            }
            var promptChars = request.Instruction.Length + request.Prompt.Length;
            try
            {
                var answer = await runner.Ai.AskAsync(request with { Model = model }, cancellationToken);
                await UsedAsync(answer.Usage, promptChars, answer.Json.GetRawText().Length);
                return answer;
            }
            catch (AiAnswerException unusable)
            {
                await UsedAsync(unusable.Usage, promptChars, 0);
                throw;
            }
            catch (OperationCanceledException) when (!run.IsFinished)
            {
                // Stopped while waiting for the reply (a cancel, the time limit, shutdown): the prompt was sent.
                await UsedAsync(null, promptChars, 0);
                throw;
            }
        }

        /// <summary>Charges what the turn used, or gives the hold back when it isn't charged or used nothing.</summary>
        public async Task SettleAsync(bool charged)
        {
            if (_hold is null)
                return;
            if (charged)
                _hold.Use(_used);
            await _hold.DisposeAsync();
        }

        private async Task UsedAsync(AiUsage? reported, int promptChars, int outputChars)
        {
            // Without the provider's counts: four characters a token.
            var used = reported ?? new AiUsage((promptChars + 3) / 4, 0, (outputChars + 3) / 4);
            _used += model.Weigh(used)!.Value;
            run.RecordUsage(used.Input, used.Output);
            // A cancel saved meanwhile stops the turn here.
            await runner.SaveAsync(run);
        }
    }
}
