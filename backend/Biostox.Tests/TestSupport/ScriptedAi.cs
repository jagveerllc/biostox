using System.Text.Json;
using Jagveer.Platform.Runtime.Ai;
using Microsoft.Extensions.Options;

namespace Biostox.Tests.TestSupport;

/// <summary>A model that always gives the same answer, or fails when it has none.</summary>
internal sealed class ScriptedAi(string? response, bool refused = false) : IAiClient
{
    public static readonly IOptions<AiOptions> Settings = Options.Create(new AiOptions { Provider = AiProvider.OpenAI, Model = "stub-model" });

    public List<AiRequest> Requests { get; } = [];

    public Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return response is null
            ? throw (refused ? new AiRefusedException("too many requests") : new HttpRequestException("provider unavailable"))
            : Task.FromResult(new AiAnswer(JsonDocument.Parse(response).RootElement, new AiUsage(120, 0, 30)));
    }
}
