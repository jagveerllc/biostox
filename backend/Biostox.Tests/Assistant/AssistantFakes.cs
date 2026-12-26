using System.Collections.Concurrent;
using System.Text.Json;
using Biostox.Application.Assistant;
using Biostox.Application.Tools;
using FluentAssertions;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Ai;

namespace Biostox.Tests.Assistant;

/// <summary>
/// A model that replies with scripted steps, in order: each reply sees the request (to quote from the prompt), or is an
/// exception to throw. With nothing left to say, it answers "Done.".
/// </summary>
internal sealed class ScriptedSteps
{
    private readonly ConcurrentQueue<Func<AiRequest, CancellationToken, Task<AiAnswer>>> _replies = new();

    public ConcurrentQueue<AiRequest> Requests { get; } = new();

    public AiUsage? Usage { get; set; } = new(1000, 0, 200);

    public ScriptedSteps Json(string json) => Then((_, _) => Task.FromResult(Reply(json)));

    public ScriptedSteps Json(Func<AiRequest, string> json) => Then((r, _) => Task.FromResult(Reply(json(r))));

    public ScriptedSteps Tool(string tool, object? args = null) =>
        Json(JsonSerializer.Serialize(new { kind = "tool", tool, args = args ?? new { } }));

    public ScriptedSteps Answer(string answer, params (string Id, string Quote)[] citations) =>
        Json(JsonSerializer.Serialize(new { kind = "answer", answer, citations = citations.Select(c => new { id = c.Id, quote = c.Quote }) }));

    public ScriptedSteps Invalid() =>
        Then((_, _) => throw new AiAnswerException("The model's assistant_step can't be used: the answer isn't JSON.", Usage));

    public ScriptedSteps Declined() =>
        Then((_, _) => throw new AiAnswerException("The model's assistant_step can't be used: it stopped with SAFETY.", Usage, declined: true));

    public ScriptedSteps Throw(Exception exception) => Then((_, _) => throw exception);

    /// <summary>A call that waits until it is cancelled.</summary>
    public ScriptedSteps Hang() => Then(async (_, ct) =>
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new InvalidOperationException("unreachable");
    });

    public ScriptedSteps Then(Func<AiRequest, CancellationToken, Task<AiAnswer>> reply)
    {
        _replies.Enqueue(reply);
        return this;
    }

    public Task<AiAnswer> NextAsync(AiRequest request, CancellationToken cancellationToken)
    {
        Requests.Enqueue(request);
        return _replies.TryDequeue(out var reply) ? reply(request, cancellationToken) : Task.FromResult(Reply("""{"kind":"answer","answer":"Done."}"""));
    }

    private AiAnswer Reply(string json)
    {
        using var document = JsonDocument.Parse(json);
        return new AiAnswer(document.RootElement.Clone(), Usage);
    }
}

internal sealed class ScriptedModel(ScriptedSteps steps) : IAssistantModel
{
    public Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken) => steps.NextAsync(request, cancellationToken);
}

/// <summary>An <see cref="IAiClient"/> whose JSON replies are <see cref="Steps"/>; replaceable per test.</summary>
internal sealed class ScriptedAiClient : IAiClient
{
    public ScriptedSteps Steps { get; set; } = new();

    public Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken) =>
        Steps.NextAsync(request, cancellationToken);
}

internal sealed class RecordingObserver : IAssistantObserver
{
    public List<(string Tool, string Label)> Steps { get; } = [];

    public Task StepAsync(string tool, string label, CancellationToken cancellationToken)
    {
        Steps.Add((tool, label));
        return Task.CompletedTask;
    }
}

/// <summary>Tools with canned results; records every call.</summary>
internal sealed class FakeTools(params string[] names) : IAssistantTools
{
    public IReadOnlyList<string> Names { get; } = names.Length > 0
        ? names
        : ["search_developments", "get_development", "list_structures", "search_subjects", "landscape", "research_funding", "quarter_review", "trials_near", "list_places", "list_companies", "get_company",
            "upcoming_readouts", "search_catalog", "get_catalog_item", "get_sources", "list_follows", "list_saved_views", "whats_new"];

    public Dictionary<string, Func<IReadOnlyDictionary<string, JsonElement>, ToolResult>> Results { get; } = new(StringComparer.Ordinal);

    public List<(string Tool, IReadOnlyDictionary<string, JsonElement> Args)> Calls { get; } = [];

    public Task<ToolResult> InvokeAsync(string name, IReadOnlyDictionary<string, JsonElement> args, CancellationToken cancellationToken)
    {
        Calls.Add((name, args));
        if (!Names.Contains(name))
            throw new ToolException(ToolErrors.NotFound, $"There is no tool {name}.");
        return Task.FromResult(Results.TryGetValue(name, out var result)
            ? result(args)
            : throw new ToolException(ToolErrors.NotFound, "Not found."));
    }

    /// <summary>search_developments answering with these cards (id, title, summary).</summary>
    public FakeTools Search(params (string Id, string Title, string Summary)[] cards) => Cards("search_developments", cards);

    /// <summary><paramref name="tool"/> (search_developments or whats_new) answering with these cards.</summary>
    public FakeTools Cards(string tool, params (string Id, string Title, string Summary)[] cards)
    {
        Results[tool] = _ =>
        {
            var structured = JsonSerializer.SerializeToElement(new
            {
                total = cards.Length,
                items = cards.Select(c => new { id = c.Id, kind = "ClinicalStudy", title = c.Title, date = "2026-11-20", publisher = "ClinicalTrials.gov", summary = c.Summary }),
                nextCursor = (string?)null,
                truncated = false
            });
            var text = $"{ToolText.Notice}\n\n{cards.Length} developments match; {cards.Length} shown.\n\n" + string.Concat(cards.Select((c, i) =>
                $"{i + 1}. **{ToolText.Inline(c.Title)}** · ClinicalStudy · 2026-11-20 · ClinicalTrials.gov · id `{c.Id}`\n   {ToolText.Inline(c.Summary, 280)}\n"));
            return new ToolResult(structured, text);
        };
        return this;
    }
}

/// <summary>
/// Records every reservation and how it ended. <see cref="Balanced"/>: each reservation got exactly one commit or one
/// release, never both.
/// </summary>
internal sealed class RecordingUsageMeter : IUsageMeter
{
    private readonly Lock _gate = new();

    public List<(string Operation, decimal Quantity)> Reserved { get; } = [];
    public List<(string Operation, decimal Quantity)> Committed { get; } = [];
    public List<string> Released { get; } = [];

    /// <summary>Thrown by the next reservations instead of holding usage.</summary>
    public Exception? Refuse { get; set; }

    /// <summary>Runs while the next reservation is made (once).</summary>
    public Func<Task>? OnReserve { get; set; }

    /// <summary>The operation is the hold's ID too.</summary>
    public async Task<UsageHold> ReserveAsync(string workspaceId, string accountSub, string meter, decimal quantity, string operation,
        CancellationToken ct)
    {
        if (Refuse is { } refusal)
            throw refusal;
        lock (_gate)
            Reserved.Add((operation, quantity));
        if (OnReserve is { } hook)
        {
            OnReserve = null;
            await hook();
        }
        return new UsageHold(this, operation, DateTimeOffset.UtcNow.AddMinutes(15));
    }

    public Task<bool> CommitAsync(string holdId, decimal quantity)
    {
        lock (_gate)
            Committed.Add((holdId, quantity));
        return Task.FromResult(true);
    }

    public Task ReleaseAsync(string holdId)
    {
        lock (_gate)
            Released.Add(holdId);
        return Task.CompletedTask;
    }

    public Task<DateTimeOffset?> ExtendAsync(string holdId, int minutes, CancellationToken ct) =>
        throw new NotSupportedException("A turn ends before its hold runs out.");

    public void Balanced()
    {
        lock (_gate)
        {
            var ended = Committed.Select(c => c.Operation).Concat(Released).ToList();
            ended.Should().OnlyHaveUniqueItems("a reservation ends once");
            ended.Should().BeEquivalentTo(Reserved.Select(r => r.Operation), "every reservation is committed or released");
        }
    }
}
