using Biostox.Domain.Intelligence;

namespace Biostox.Domain.Assistant;

public enum AssistantRunStatus
{
    Running,
    Succeeded,
    Failed,
    Cancelled
}

/// <summary>Where the person asked from: the Explore filters and the open development, both optional.</summary>
public sealed record AssistantContext(ExploreFilters? Filters, string? ItemId);

/// <summary>The record kinds an answer can cite.</summary>
public static class AssistantCitationKinds
{
    public const string Development = "development";
    public const string Catalog = "catalog";
}

/// <summary>
/// A citation in an answer: its number as the answer's [n] marks use it, a development or Catalogs
/// entry a tool returned in this run, its title as the tool returned it, the quote the model gave, and whether the
/// quote was found in that record's text.
/// </summary>
public sealed record AssistantCitation(int Number, string Id, string Kind, string Title, string Quote, bool Verified);

/// <summary>One tool step of a run, as the stream shows it: the tool and a short label ("Searching developments").</summary>
public sealed record AssistantStepEntry(string Tool, string Label);

/// <summary>
/// One question to the assistant and what came of it (table <c>AssistantRuns</c>): the steps it took,
/// the model calls and tokens it used, and an answer with citations or a message for the person. Only its person
/// sees it; it is pruned after 30 days.
/// </summary>
public sealed class AssistantRun
{
    public const int MaxQuestionLength = 2000;
    public const int MaxAnswerLength = 4000;
    public const int MaxQuoteLength = 300;
    public const int MaxErrorLength = 500;
    public const int MaxLabelLength = 200;
    public const int MaxProviderLength = 50;
    public const int MaxModelLength = 200;

    private AssistantRun()
    {
    }

    public Guid Id { get; private set; }
    public Guid ThreadId { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid UserId { get; private set; }
    public string Question { get; private set; } = "";
    public AssistantContext Context { get; private set; } = new(null, null);
    public AssistantRunStatus Status { get; private set; }
    public string? Answer { get; private set; }
    public IReadOnlyList<AssistantCitation> Citations { get; private set; } = [];
    public IReadOnlyList<AssistantStepEntry> StepLog { get; private set; } = [];

    /// <summary>Tool steps taken.</summary>
    public int Steps { get; private set; }

    /// <summary>Model calls made or about to be made (each counted before it is sent), repairs included.</summary>
    public int ModelCalls { get; private set; }

    public long PromptTokens { get; private set; }
    public long OutputTokens { get; private set; }
    public string? ModelProvider { get; private set; }
    public string? ModelName { get; private set; }

    /// <summary>Why it failed, in words for the person (never internals).</summary>
    public string? Error { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }

    public bool IsFinished => Status != AssistantRunStatus.Running;

    public static AssistantRun Start(Guid threadId, Guid workspaceId, Guid userId, string question, AssistantContext context, DateTimeOffset now)
    {
        if (threadId == Guid.Empty || workspaceId == Guid.Empty || userId == Guid.Empty)
            throw new RuleException(400, "A run belongs to a thread, a workspace and a person.");
        if (string.IsNullOrWhiteSpace(question) || question.Length > MaxQuestionLength)
            throw new RuleException(400, $"A question has 1 to {MaxQuestionLength} characters.");
        return new AssistantRun
        {
            Id = Guid.NewGuid(), ThreadId = threadId, WorkspaceId = workspaceId, UserId = userId, Question = question, Context = context,
            Status = AssistantRunStatus.Running, CreatedAt = now
        };
    }

    public void RecordModel(string provider, string model)
    {
        ModelProvider = StoredText.Cut(provider, MaxProviderLength);
        ModelName = StoredText.Cut(model, MaxModelLength);
    }

    /// <summary>A model call about to be made: counted first, so a call that fails still counts toward the caps.</summary>
    public int BeginModelCall() => ++ModelCalls;

    /// <summary>What a model call used.</summary>
    public void RecordUsage(long promptTokens, long outputTokens)
    {
        PromptTokens += Math.Max(0, promptTokens);
        OutputTokens += Math.Max(0, outputTokens);
    }

    /// <summary>A tool step, for the stream.</summary>
    public void RecordStep(string tool, string label)
    {
        Steps++;
        StepLog = [.. StepLog, new AssistantStepEntry(tool, StoredText.Cut(label, MaxLabelLength))];
    }

    /// <summary>Ends the run with its answer. A run that ended meanwhile (a cancel) is left as it is.</summary>
    public void Succeed(string answer, IReadOnlyList<AssistantCitation> citations, DateTimeOffset now)
    {
        if (IsFinished)
            return;
        Answer = StoredText.Cut(answer, MaxAnswerLength);
        Citations = citations.ToList();
        Status = AssistantRunStatus.Succeeded;
        CompletedAt = now;
    }

    /// <summary>Ends the run as failed with a message for the person. A finished run is left as it is.</summary>
    public void Fail(string message, DateTimeOffset now)
    {
        if (IsFinished)
            return;
        Error = StoredText.Cut(message, MaxErrorLength);
        Status = AssistantRunStatus.Failed;
        CompletedAt = now;
    }

    /// <summary>Stopped by its person; false when it had already ended.</summary>
    public bool Cancel(DateTimeOffset now)
    {
        if (IsFinished)
            return false;
        Status = AssistantRunStatus.Cancelled;
        CompletedAt = now;
        return true;
    }
}

/// <summary>
/// A conversation (table <c>AssistantThreads</c>): one person's questions in one workspace, titled by the first. Each
/// question is an <see cref="AssistantRun"/>; up to three earlier answered ones go into the next prompt.
/// </summary>
public sealed class AssistantThread
{
    public const int MaxTitleLength = 200;

    private AssistantThread()
    {
    }

    public Guid Id { get; private set; }
    public Guid WorkspaceId { get; private set; }
    public Guid UserId { get; private set; }
    public string Title { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static AssistantThread Start(Guid workspaceId, Guid userId, string firstQuestion, DateTimeOffset now)
    {
        if (workspaceId == Guid.Empty || userId == Guid.Empty)
            throw new RuleException(400, "A thread belongs to a workspace and a person.");
        return new AssistantThread
        {
            Id = Guid.NewGuid(), WorkspaceId = workspaceId, UserId = userId, Title = TitleOf(firstQuestion), CreatedAt = now, UpdatedAt = now
        };
    }

    /// <summary>A question was added.</summary>
    public void Touch(DateTimeOffset now) => UpdatedAt = now;

    /// <summary>The question's first line, whitespace collapsed, at most <see cref="MaxTitleLength"/> characters.</summary>
    public static string TitleOf(string question)
    {
        var line = question.Split('\n').Select(l => string.Join(' ', l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .FirstOrDefault(l => l.Length > 0) ?? "Question";
        return StoredText.Cut(line, MaxTitleLength, ellipsis: true);
    }
}
