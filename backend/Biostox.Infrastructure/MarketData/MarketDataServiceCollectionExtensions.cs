using Biostox.Application.Markets;
using Biostox.Infrastructure.Finnhub;
using Biostox.Infrastructure.Iex;
using Biostox.Infrastructure.Polygon;
using Jagveer.Platform.Runtime.Outbound;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.MarketData;

public static class MarketDataServiceCollectionExtensions
{
    /// <summary>
    /// Markets: the Finnhub (quotes) and Polygon (daily closes) clients, each paced to its <c>RequestsPerMinute</c>;
    /// <c>Markets:Issuers</c>; the Markets read side; and, when <paramref name="runsWorker"/>, the worker that caches the
    /// prices. Every provider is optional: without one nothing is asked and the Markets lens shows companies without prices.
    /// The clients ask through <see cref="OutboundHttp"/>, which is added apart.
    /// </summary>
    public static IServiceCollection AddBiostoxMarketData(this IServiceCollection services, IConfiguration configuration, bool runsWorker)
    {
        services.AddOptions<FinnhubOptions>()
            .Bind(configuration.GetSection(FinnhubOptions.SectionName))
            .Validate<IOptions<OutboundOptions>>((o, outbound) => MayAsk(o.BaseUrl, outbound.Value), "Finnhub:BaseUrl must be an https:// URL, or an http:// one of a host in Outbound:AllowedHosts.")
            .Validate(o => o.RequestsPerMinute >= 0, "Finnhub:RequestsPerMinute must be 0 (no limit) or more.")
            .ValidateOnStart();
        services.AddOptions<PolygonOptions>()
            .Bind(configuration.GetSection(PolygonOptions.SectionName))
            .Validate<IOptions<OutboundOptions>>((o, outbound) => MayAsk(o.BaseUrl, outbound.Value), "Polygon:BaseUrl must be an https:// URL, or an http:// one of a host in Outbound:AllowedHosts.")
            .Validate(o => o.RequestsPerMinute >= 0, "Polygon:RequestsPerMinute must be 0 (no limit) or more.")
            .ValidateOnStart();

        services.AddOptions<IexOptions>()
            .Bind(configuration.GetSection(IexOptions.SectionName))
            .Validate<IOptions<OutboundOptions>>((o, outbound) => MayAsk(o.BaseUrl, outbound.Value), "Iex:BaseUrl must be an https:// URL, or an http:// one of a host in Outbound:AllowedHosts.")
            .ValidateOnStart();

        // One pacer per provider for the whole process: every request to a provider shares its budget.
        services.AddSingleton<MarketDataPacers>();
        services.AddTransient<IFinnhubClient>(sp => ActivatorUtilities.CreateInstance<FinnhubClient>(sp, sp.GetRequiredService<MarketDataPacers>().Finnhub));
        services.AddTransient<IPolygonClient>(sp => ActivatorUtilities.CreateInstance<PolygonClient>(sp, sp.GetRequiredService<MarketDataPacers>().Polygon));

        services.AddOptions<MarketsOptions>().Bind(configuration.GetSection(MarketsOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<MarketsOptions>, MarketsOptionsValidator>();
        services.AddSingleton<MarketDataSettings>();
        services.AddScoped<IMarketReader, MarketReader>();
        services.AddScoped<IConfiguredIssuers, ConfiguredIssuers>();
        services.AddScoped<MarketDataSync>();
        if (runsWorker)
            services.AddHostedService<MarketDataWorker>();
        return services;
    }

    /// <summary>
    /// The worker that reads IEX's and the SEC's price files. Apart from <see cref="AddBiostoxMarketData"/>, because it fetches
    /// the SEC's through ingestion's client, which a process that only migrates the database doesn't have.
    /// </summary>
    public static IServiceCollection AddFilePrices(this IServiceCollection services) =>
        services.AddScoped<IexClient>().AddScoped<FilePrices>().AddHostedService<FilePricesWorker>();

    // Requests have the key in them, and nobody on the way may change the prices.
    private static bool MayAsk(string? value, OutboundOptions outbound) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps ||
         uri.Scheme == Uri.UriSchemeHttp && outbound.AllowedHosts?.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase) == true);
}
