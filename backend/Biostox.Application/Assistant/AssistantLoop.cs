using System.Text;
using System.Text.Json;
using Biostox.Application.Common;
using Biostox.Application.Explore;
using Biostox.Application.Follows;
using Biostox.Application.Tools;
using Biostox.Domain;
using Biostox.Domain.Assistant;
using Biostox.Domain.Intelligence;
using Jagveer.Platform.Runtime.Ai;

namespace Biostox.Application.Assistant;

/// <summary>The loop's limits, from <see cref="AssistantOptions"/>.</summary>
public sealed record AssistantLimits(int MaxSteps, int MaxModelCalls, int MaxPromptTokens)
{
    public static AssistantLimits Default { get; } = new(AssistantOptions.MaxSteps, AssistantOptions.MaxModelCalls, AssistantOptions.MaxPromptTokens);
}

/// <summary>What a turn produced, and what it took.</summary>
public sealed record AssistantResult(string Answer, IReadOnlyList<AssistantCitation> Citations, int Steps, int ModelCalls, long PromptTokens);

/// <summary>The turn couldn't finish; <see cref="Exception.Message"/> is for the person.</summary>
public sealed class AssistantFailedException(string message) : Exception(message);

/// <summary>One model call for one step (the runner counts what each used).</summary>
public interface IAssistantModel
{
    Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken);
}

/// <summary>Told of each tool step as it is taken, for the stream.</summary>
public interface IAssistantObserver
{
    Task StepAsync(string tool, string label, CancellationToken cancellationToken);
}

/// <summary>
/// The assistant's JSON step loop: every reply is one <c>assistant_step</c> from
/// <see cref="IAiClient.AskAsync"/>, so it works on every provider. A tool step runs one of the assistant's
/// read tools as the person (<see cref="IAssistantTools"/>) and its result joins the prompt as data; an answer step
/// ends the turn.
/// <list type="bullet">
/// <item><b>Limits.</b> At most <c>MaxSteps</c> tool steps, then one answer without tools; at most <c>MaxModelCalls</c>
/// model calls, repairs included, the last of which must be the answer; at most <c>MaxPromptTokens</c> prompt tokens
/// over all calls: each result is cut so that the next call and a final one still fit, and when nothing more fits the
/// next call is the final one.</item>
/// <item><b>Repairs.</b> A reply that isn't a usable step (not JSON for the schema, an unknown tool, a tool after the
/// last step, an empty answer) gets a correction and another call, at most <see cref="MaxRepairs"/> times. A question
/// that the provider's safety rules decline ends the turn.</item>
/// <item><b>Steps.</b> The prompt has each step taken with its result, so the model knows what it asked for; the same step
/// again isn't run.</item>
/// <item><b>Data, not instructions.</b> Tool results go in as CDATA. Only the assistant's tools can run, with only
/// their own arguments. The open item is read through <c>get_development</c> as the person, like any other.
/// Citations are kept only for records a tool returned in this turn, and verified against their text.</item>
/// <item><b>What it found.</b> A turn that can't finish still has the records it read (<see cref="WhatItFound"/>).</item>
/// </list>
/// One loop runs one turn.
/// </summary>
public sealed class AssistantLoop(IAssistantModel model, IAssistantTools tools, IAssistantObserver observer, AssistantLimits limits)
{
    private readonly AssistantMaterial _material = new();
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);

    public const int MaxRepairs = 2;

    /// <summary>The most one tool result adds to the prompt, in tokens (about four characters each).</summary>
    public const int MaxResultTokens = 4000;

    /// <summary>The same for one record. The longest FDA label, Keytruda's, fits.</summary>
    public const int MaxRecordTokens = 5000;

    private const string RecordTool = "get_development";

    /// <summary>The open development's share of the first prompt, in characters.</summary>
    public const int OpenItemChars = 6000;

    /// <summary>A result smaller than this many tokens isn't worth a step: the next call is the final one instead.</summary>
    private const int MinResultTokens = 250;

    private const int CharsPerToken = 4;

    /// <summary>No text has fewer. A provider that counts more has counted something else too, and the results must stay readable.</summary>
    private const double MinCharsPerToken = 0.5;

    /// <summary>The records an unfinished turn lists.</summary>
    private const int MaxFound = 10;

    public async Task<AssistantResult> RunAsync(AssistantQuestion question, CancellationToken cancellationToken)
    {
        var head = AssistantPrompt.Head(question, await OpenItemAsync(question.Context.ItemId, cancellationToken));
        var schema = AssistantStepSchema.For(tools.Names);
        var steps = new StringBuilder();
        int toolSteps = 0, calls = 0, repairs = 0;
        long promptTokens = 0;
        // What a token holds in this turn, once the provider has counted a prompt: names, IDs and dates take more tokens than prose.
        double charsPerToken = CharsPerToken;
        var final = limits.MaxSteps == 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (calls >= limits.MaxModelCalls)
                throw new AssistantFailedException("The assistant couldn't finish within the model calls one question may make. Try a narrower question.");
            // The last call a turn may make is its answer.
            if (calls == limits.MaxModelCalls - 1)
                final = true;
            var user = Prompt(head, steps, limits.MaxSteps - toolSteps, final);
            var characters = AssistantPrompt.SystemPrompt.Length + user.Length;
            var estimate = (long)Math.Ceiling(characters / charsPerToken);
            // Room for this call and a final one after it, or this is the final one.
            if (!final && promptTokens + 2 * estimate > limits.MaxPromptTokens)
            {
                final = true;
                user = Prompt(head, steps, 0, final);
            }
            if (promptTokens + estimate > limits.MaxPromptTokens)
                throw new AssistantFailedException("This question needs more reading than one turn allows. Try a narrower question.");

            var request = new AiRequest(AssistantPrompt.SystemPrompt, user, AssistantStepSchema.Name, schema, AssistantOptions.MaxOutputTokens);
            AiAnswer reply;
            try
            {
                calls++;
                reply = await model.AskAsync(request, cancellationToken);
            }
            catch (AiAnswerException ex)
            {
                promptTokens += ex.Usage?.Input ?? estimate;
                if (ex.Declined)
                    throw new AssistantFailedException("The AI model declined to answer this question. Try asking it another way.");
                if (repairs >= MaxRepairs)
                    throw new AssistantFailedException("The model's replies weren't valid steps. Try again.");
                repairs++;
                var detail = ex.Message.IndexOf(": ", StringComparison.Ordinal) is var at and >= 0 ? StoredText.Cut(ex.Message[(at + 2)..].TrimEnd('.'), 200) : "";
                steps.Append(AssistantPrompt.Correction(
                    $"Your last reply wasn't one JSON step that fits the schema ({detail}). Reply with exactly one JSON step."));
                continue;
            }
            if (reply.Usage is { Input: > 0 } counted)
            {
                estimate = counted.Input;
                charsPerToken = Math.Clamp((double)characters / estimate, MinCharsPerToken, CharsPerToken);
            }
            promptTokens += estimate;

            var step = AssistantStep.FromJson(reply.Json);
            if (Check(step, final) is { } problem)
            {
                if (repairs >= MaxRepairs)
                    throw new AssistantFailedException("The model's replies weren't usable steps. Try again.");
                repairs++;
                steps.Append(AssistantPrompt.Correction(problem));
                continue;
            }

            if (step.Kind == AssistantStepSchema.AnswerKind)
            {
                var (answer, citations) = _material.Verify(UntrustedText.Clean(step.Answer!.Trim()), step.Citations);
                return new AssistantResult(StoredText.Cut(answer, AssistantRun.MaxAnswerLength), citations, toolSteps, calls, promptTokens);
            }

            var taken = AssistantPrompt.Step(step.Tool!, step.Args);
            if (!_taken.Add(taken))
            {
                steps.Append(AssistantPrompt.Note($"You have already taken the step {taken}, and its result is above. Take another one, or answer."));
                continue;
            }

            // A result must leave room for the next call and a final one.
            var resultTokens = (int)Math.Min(step.Tool == RecordTool ? MaxRecordTokens : MaxResultTokens, (limits.MaxPromptTokens - promptTokens) / 2 - estimate - 500);
            if (resultTokens < MinResultTokens)
            {
                final = true;
                steps.Append(AssistantPrompt.Note("There's no room to read more in this turn."));
                continue;
            }
            toolSteps++;
            var (markup, label) = await RunToolAsync(step, (int)(resultTokens * charsPerToken), cancellationToken);
            steps.Append(AssistantPrompt.Taken(taken)).Append(markup);
            await observer.StepAsync(step.Tool!, label, cancellationToken);
            if (toolSteps >= limits.MaxSteps)
                final = true;
        }
    }

    /// <summary>
    /// An answer for a turn that couldn't write its own: why, and the records its searches and reads returned, each cited.
    /// Null when it read none, so there is nothing to show.
    /// </summary>
    public (string Answer, IReadOnlyList<AssistantCitation> Citations)? WhatItFound(string reason)
    {
        var (_, citations) = _material.Verify("", _material.Read(MaxFound));
        return citations.Count == 0
            ? null
            : ($"{reason} These are the records it had found:\n" + string.Join('\n', citations.Select(c => $"- {c.Title} [{c.Number}]")), citations);
    }

    private static string Prompt(string head, StringBuilder steps, int stepsLeft, bool final) =>
        head + (steps.Length > 0 ? "<steps>\n" + steps + "</steps>\n" : "") + AssistantPrompt.Tail(stepsLeft, final);

    /// <summary>Why the step can't be used, in words for the model; null when it can.</summary>
    private string? Check(AssistantStep step, bool final) => step.Kind switch
    {
        AssistantStepSchema.ToolKind when final => "There are no more tool steps. Reply with your answer step.",
        AssistantStepSchema.ToolKind when step.Tool is null || !tools.Names.Contains(step.Tool, StringComparer.Ordinal) =>
            $"There is no tool \"{StoredText.Cut(step.Tool ?? "", 60)}\". The tools are {string.Join(", ", tools.Names)}.",
        AssistantStepSchema.ToolKind => null,
        AssistantStepSchema.AnswerKind => string.IsNullOrWhiteSpace(step.Answer) ? "An answer step needs \"answer\"." : null,
        _ => "\"kind\" is tool or answer."
    };

    /// <summary>The development the person has open, read as them; nothing when it can't be (unknown, or not theirs to read).</summary>
    private async Task<string?> OpenItemAsync(string? itemId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(itemId) || !tools.Names.Contains(RecordTool, StringComparer.Ordinal))
            return null;
        try
        {
            var args = new Dictionary<string, JsonElement> { ["id"] = JsonSerializer.SerializeToElement(itemId) };
            var result = await tools.InvokeAsync(RecordTool, args, cancellationToken);
            var (text, cut) = Fit(result.Text, OpenItemChars);
            _material.Add(RecordTool, result.Structured, text);
            return AssistantPrompt.ToolResult(RecordTool, text, cut);
        }
        catch (ToolException)
        {
            return null;
        }
    }

    /// <summary>Runs a tool step and gives its result as markup with the step's label; a refusal is the result too.</summary>
    private async Task<(string Markup, string Label)> RunToolAsync(AssistantStep step, int maxChars, CancellationToken cancellationToken)
    {
        var tool = step.Tool!;
        try
        {
            var result = await tools.InvokeAsync(tool, step.Args, cancellationToken);
            var (text, cut) = Fit(result.Text, maxChars);
            _material.Add(tool, result.Structured, text);
            return (AssistantPrompt.ToolResult(tool, text, cut), Label(tool, step.Args, result.Structured));
        }
        catch (ToolException refusal)
        {
            return (AssistantPrompt.ToolRefusal(tool, refusal.Code, StoredText.Cut(refusal.Message, 300)), Label(tool, step.Args, null));
        }
    }

    /// <summary>The text cut at a line boundary to at most <paramref name="maxChars"/>, and whether it was cut.</summary>
    internal static (string Text, bool Cut) Fit(string text, int maxChars)
    {
        if (text.Length <= maxChars)
            return (text, false);
        if (maxChars <= 0)
            return ("…", true);
        var end = text.LastIndexOf('\n', maxChars - 1);
        if (end < maxChars / 2)
        {
            end = maxChars;
            if (char.IsHighSurrogate(text[end - 1]))
                end--;
        }
        return (text[..end] + "\n…", true);
    }

    /// <summary>What the stream shows for a step.</summary>
    /// <remarks>A new Ask tool needs its label here (AssistantTests checks every one).</remarks>
    internal static string Label(string tool, IReadOnlyDictionary<string, JsonElement> args, JsonElement? result)
    {
        string? Arg(string name) => args.TryGetValue(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s
            ? StoredText.Cut(s.Trim(), 80)
            : null;
        string? Result(string name) => result is { ValueKind: JsonValueKind.Object } r && r.TryGetProperty(name, out var v)
                                       && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s
            ? StoredText.Cut(s.Trim(), 100)
            : null;
        return tool switch
        {
            "search_developments" => Arg("q") is { } q ? $"Searching developments for “{q}”" : "Searching developments",
            "get_development" => Result("title") is { } title ? $"Reading “{title}”" : "Reading a development",
            "list_structures" => "Counting developments by structure",
            "search_subjects" => Arg("search") is { } search ? $"Looking up subjects matching “{search}”" : "Looking up subjects",
            "landscape" => Arg("rows") switch
            {
                nameof(SubjectKind.Intervention) => "Counting studies by treatment and phase",
                nameof(SubjectKind.Condition) => "Counting studies by condition and phase",
                _ => "Counting studies by organization and phase"
            },
            "research_funding" => Arg("q") is { } q ? $"Adding up awards for “{q}”" : "Adding up awards by organization",
            "quarter_review" => Quarter.Parse(Arg("quarter")) is { } quarter ? $"Reviewing {quarter.Label}" : "Reviewing this quarter",
            "trials_near" => Arg("near") is { } near ? $"Finding trials that recruit near {near}" : "Finding trials nearby",
            "list_places" => "Looking up places",
            "list_companies" => "Listing companies",
            "get_company" => Arg("company") is { } company ? $"Reading {company.ToUpperInvariant()}'s records" : "Reading a company's records",
            "upcoming_readouts" => Arg("list") switch
            {
                nameof(ReadoutList.Overdue) => "Finding overdue studies",
                nameof(ReadoutList.AwaitingResults) => "Finding studies waiting for results",
                nameof(ReadoutList.Stopped) => "Finding studies that stopped",
                nameof(ReadoutList.FdaDates) => "Finding the FDA's dates",
                _ => "Finding studies due to read out"
            },
            "search_catalog" => Arg("q") is { } q ? $"Searching Catalogs for “{q}”" : "Searching Catalogs",
            "get_catalog_item" => Result("name") is { } name ? $"Reading the Catalogs entry “{name}”" : "Reading a Catalogs entry",
            "get_sources" => "Checking when the sources were updated",
            "list_follows" => "Reading what you follow",
            "list_saved_views" => "Reading the workspace's saved views",
            "whats_new" => "Checking what's new for your follows",
            _ => tool
        };
    }
}
