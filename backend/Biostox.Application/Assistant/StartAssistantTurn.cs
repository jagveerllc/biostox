using Biostox.Application.Common;
using Biostox.Application.Explore;
using Biostox.Application.Workspaces;
using Biostox.Domain.Assistant;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Workspaces;
using FluentValidation;
using Jagveer.Platform.Contracts;
using Jagveer.Platform.Runtime;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Ai;
using Jagveer.Platform.Runtime.Workspaces;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biostox.Application.Assistant;

/// <summary>
/// Asks the assistant a question, in a new thread or one of the person's own (<see cref="ThreadId"/>).
/// It runs in this API process's queue; the answer is the run and its thread (202).
/// <list type="bullet">
/// <item><b>Who.</b> Members and above (it spends AI tokens attributed to the person); Viewers get 403, a workspace the
/// person isn't in 404.</item>
/// <item><b>Gates.</b> AI off or <c>Features:assistant=false</c>: 404 <c>feature-disabled</c>. A plan without <c>ai</c>: 402
/// <c>feature-not-included</c>. The workspace's daily model calls: 402 <c>limit-reached</c>.</item>
/// <item><b>Limits.</b> <c>Assistant:RequestsPerHour</c> per person, one running turn per person, and this process's
/// queue: 429 <c>rate-limited</c> with <c>Retry-After</c>. Neither the hour nor the day is capped in a workspace of who
/// runs the installation (<see cref="WorkspaceEntitlements.UsageUnlimited"/>).</item>
/// <item><b>Model.</b> <see cref="Model"/> is one of the offered models (<see cref="AiModels"/>, public in
/// <c>/api/config</c>), else 400; null is <c>Ai:Model</c>. The run keeps it, and each call's <c>ai_tokens</c> count
/// times its usage multiplier.</item>
/// </list>
/// </summary>
public sealed record StartAssistantTurn(string Sub, string Slug, string Question, AssistantContext? Context, Guid? ThreadId, string? Model = null)
    : IRequest<AssistantTurnStarted>
{
    /// <summary>What <c>Commerce:Resources</c> calls Ask, when a deployment sells it on its own.</summary>
    public const string Part = "assistant";
}

public sealed class StartAssistantTurnValidator : AbstractValidator<StartAssistantTurn>
{
    public StartAssistantTurnValidator()
    {
        RuleFor(x => x.Question).NotEmpty().WithMessage("Ask the assistant something.")
            .Must(q => q.Trim().Length > 0).WithMessage("Ask the assistant something.")
            .MaximumLength(AssistantRun.MaxQuestionLength).WithMessage($"A question is at most {AssistantRun.MaxQuestionLength} characters.");
        RuleFor(x => x.Context!.ItemId).MaximumLength(160).When(x => x.Context is not null);
        RuleFor(x => x.Context!.Filters!).SetValidator(new ExploreFiltersValidator())
            .Must(f => f.Since is null || ExploreFilterRules.SinceValues.Contains(f.Since) || Quarter.Parse(f.Since) is not null)
            .WithMessage("since is 30d, 90d, 1y, all or a quarter such as 2026q3.")
            .When(x => x.Context?.Filters is not null);
    }
}

public sealed class StartAssistantTurnHandler(
    WorkspaceAccess access,
    Purchases purchases,
    IAssistantStore store,
    AssistantQueue queue,
    IOptions<AiOptions> ai,
    AiModels models,
    IOptions<AssistantOptions> options,
    InstanceConfiguration instance,
    TimeProvider clock,
    ILogger<StartAssistantTurnHandler> logger) : IRequestHandler<StartAssistantTurn, AssistantTurnStarted>
{
    public const string ViewerMessage = "Ask is for Members, Admins and Owners: each answer uses AI tokens attributed to the person asking.";

    public async Task<AssistantTurnStarted> Handle(StartAssistantTurn request, CancellationToken cancellationToken)
    {
        if (!models.Enabled)
            throw new FeatureDisabledException("ai");
        if (!instance.Enabled("assistant"))
            throw new FeatureDisabledException("assistant");
        var model = models.Choose(request.Model);

        var caller = await access.RequireAsync(request.Sub, request.Slug, cancellationToken);
        if (!caller.Role.Allows(WorkspacePermission.EditContent))
            throw new RuleException(403, ViewerMessage);
        caller.Plan.RequireAi();
        var (user, workspace) = (caller.User, caller.Workspace);
        await purchases.RequireAsync(StartAssistantTurn.Part, user.Sub, cancellationToken);

        var now = clock.GetUtcNow();
        AssistantThread thread;
        var question = UntrustedText.Clean(request.Question.Trim());
        if (request.ThreadId is { } threadId)
        {
            thread = await store.GetThreadAsync(workspace.Id, user.Id, threadId, cancellationToken)
                     ?? throw new RuleException(404, "Assistant thread not found.");
            thread.Touch(now);
        }
        else
        {
            thread = AssistantThread.Start(workspace.Id, user.Id, question, now);
            store.Add(thread);
        }
        var run = AssistantRun.Start(thread.Id, workspace.Id, user.Id, question, Clean(request.Context), now);
        run.RecordModel(ai.Value.Provider.ToString().ToLowerInvariant(), model.Id);

        switch (await queue.ReserveAsync(user.Id, cancellationToken))
        {
            case AssistantQueue.Reservation.UserBusy:
                throw new AssistantRateLimitedException(StillRunning, 5);
            case AssistantQueue.Reservation.Full:
                throw new AssistantRateLimitedException("Ask is busy on this server. Try again in a few seconds.", 5);
        }
        try
        {
            store.Add(run);
            await store.SaveWithinQuotaAsync(run, starting: true, async () =>
            {
                await RequireBelowDailyCapAsync(store, options.Value, workspace, now, cancellationToken);
                if (!caller.Plan.UsageUnlimited && await store.CountStartedSinceAsync(user.Id, now.AddHours(-1), cancellationToken) >= options.Value.RequestsPerHour)
                    throw new AssistantRateLimitedException(
                        $"You've asked {options.Value.RequestsPerHour} questions in the last hour, the most this server allows. Try again later.", 600);
                if (await store.HasRunningAsync(user.Id, now - AssistantOptions.StaleAfter, cancellationToken))
                    throw new AssistantRateLimitedException(StillRunning, 5);
            }, cancellationToken);
        }
        catch
        {
            queue.Unreserve(user.Id);
            throw;
        }
        queue.Enqueue(new AssistantStart(run.Id, user.Id));
        logger.LogInformation("Assistant turn {RunId} by user {UserId} in workspace {WorkspaceId}", run.Id, user.Id, workspace.Id);
        return new AssistantTurnStarted(run.Id, thread.Id);
    }

    public const string StillRunning = "Your last question is still being answered. Wait for it, or stop it.";

    /// <summary>402 <c>limit-reached</c> when the workspace's assistant has used today's model calls.</summary>
    public static async Task RequireBelowDailyCapAsync(IAssistantStore store, AssistantOptions options, Workspace workspace, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (options.MaxModelCallsPerWorkspacePerDay is > 0 and var cap &&
            !WorkspaceEntitlements.Read(workspace.Plan, now).UsageUnlimited &&
            await store.ModelCallsSinceAsync(workspace.Id, Today(now), cancellationToken) >= cap)
            throw new AssistantDailyLimitException(cap);
    }

    /// <summary>When the UTC day of the daily limits began.</summary>
    internal static DateTimeOffset Today(DateTimeOffset now) => new(now.UtcDateTime.Date, TimeSpan.Zero);

    /// <summary>The context as stored: blank values dropped, text cleaned.</summary>
    private static AssistantContext Clean(AssistantContext? context)
    {
        if (context is null)
            return new AssistantContext(null, null);
        static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : UntrustedText.Clean(value.Trim());
        static List<string>? Known(IEnumerable<string>? values) =>
            values?.Select(v => UntrustedText.Clean(v.Trim())).Where(v => v.Length > 0).Distinct().ToList() is { Count: > 0 } known ? known : null;
        var filters = context.Filters is { } f
            ? new ExploreFilters(Blank(f.Structure), Blank(f.Q), Known(f.Domains), Blank(f.Company), Blank(f.Subject), Blank(f.Place),
                Blank(f.Since), Known(f.Kinds), Known(f.Study), Blank(f.With))
            : null;
        return new AssistantContext(filters, Blank(context.ItemId));
    }
}
