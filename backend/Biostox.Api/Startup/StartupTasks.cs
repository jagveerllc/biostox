using Biostox.Application.Markets;
using Jagveer.Platform.Runtime.Ai;
using Microsoft.Extensions.Options;

namespace Biostox.Api.Startup;

/// <summary>
/// Work done after the host is built and before it starts serving.
/// </summary>
public static class StartupTasks
{
    /// <summary>
    /// Optional integrations never stop startup. Each reports whether it is on; disabled ones log a warning and
    /// show as disabled in <c>GET /api/config</c>.
    /// </summary>
    public static void LogOptionalIntegrations(this WebApplication app)
    {
        var ai = app.Services.GetRequiredService<AiModels>();

        if (ai.Enabled)
            app.Logger.LogInformation("AI is on with model {AiModel}", ai.Default.Id);
        else
            app.Logger.LogWarning("AI is disabled (Ai:Provider is 'none'); AI features are off");

        var finnhub = app.Services.GetRequiredService<IOptions<FinnhubOptions>>().Value;
        var polygon = app.Services.GetRequiredService<IOptions<PolygonOptions>>().Value;
        var market = app.Services.GetRequiredService<MarketDataSettings>();
        if (!market.Configured)
            app.Logger.LogWarning("Market data is disabled (Iex:Enabled, Finnhub:ApiKey and Polygon:ApiKey are not set); companies show without prices");
        else if (market.FromFiles)
            app.Logger.LogInformation("Daily prices come from IEX's files, a day old");
        else if (!finnhub.IsConfigured)
            app.Logger.LogWarning("Finnhub:ApiKey is not set; companies show their last daily close from Polygon instead of a quote");
        else if (!polygon.IsConfigured)
            app.Logger.LogWarning("Polygon:ApiKey is not set; daily closes for the Markets charts come from Finnhub, if its plan includes them");
    }
}
