using Biostox.Application.Markets;
using Biostox.Infrastructure.Finnhub;
using Biostox.Infrastructure.Iex;
using Biostox.Infrastructure.Polygon;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.MarketData;

public static class MarketDataServiceCollectionExtensions
{
    // Both clients buffer the whole response (the default ResponseContentRead), so the timeout covers the body
    // too, and the buffer size caps it.
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    internal const int MaxResponseBytes = 8 * 1024 * 1024;

    /// <summary>
    /// Markets: the Finnhub (quotes) and Polygon (daily closes) clients, each paced to its <c>RequestsPerMinute</c>;
    /// <c>Markets:Issuers</c>; the Markets read side; and, when <paramref name="runsWorker"/>, the worker that caches the
    /// prices. Every provider is optional: without one nothing is asked and the Markets lens shows companies without prices.
    /// </summary>
    public static IServiceCollection AddBiostoxMarketData(this IServiceCollection services, IConfiguration configuration, bool runsWorker)
    {
        services.AddOptions<FinnhubOptions>()
            .Bind(configuration.GetSection(FinnhubOptions.SectionName))
            .Validate(o => IsHttpUrl(o.BaseUrl), "Finnhub:BaseUrl must be an absolute http(s) URL.")
            .Validate(o => o.RequestsPerMinute >= 0, "Finnhub:RequestsPerMinute must be 0 (no limit) or more.")
            .ValidateOnStart();
        services.AddOptions<PolygonOptions>()
            .Bind(configuration.GetSection(PolygonOptions.SectionName))
            .Validate(o => IsHttpUrl(o.BaseUrl), "Polygon:BaseUrl must be an absolute http(s) URL.")
            .Validate(o => o.RequestsPerMinute >= 0, "Polygon:RequestsPerMinute must be 0 (no limit) or more.")
            .ValidateOnStart();

        services.AddOptions<IexOptions>()
            .Bind(configuration.GetSection(IexOptions.SectionName))
            .Validate(o => IsHttpUrl(o.BaseUrl), "Iex:BaseUrl must be an absolute http(s) URL.")
            .ValidateOnStart();

        // One pacer per provider for the whole process: every request to a provider shares its budget.
        services.AddSingleton<MarketDataPacers>();
        services.AddHttpClient<IFinnhubClient, FinnhubClient>((http, sp) => new FinnhubClient(
                http,
                sp.GetRequiredService<IOptions<FinnhubOptions>>(),
                sp.GetRequiredService<MarketDataPacers>().Finnhub,
                sp.GetRequiredService<ILogger<FinnhubClient>>()))
            .ConfigureHttpClient(Configure);
        services.AddHttpClient<IPolygonClient, PolygonClient>((http, sp) => new PolygonClient(
                http,
                sp.GetRequiredService<IOptions<PolygonOptions>>(),
                sp.GetRequiredService<MarketDataPacers>().Polygon,
                sp.GetRequiredService<ILogger<PolygonClient>>()))
            .ConfigureHttpClient(Configure);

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
    public static IServiceCollection AddFilePrices(this IServiceCollection services)
    {
        services.AddHttpClient<IexClient>();
        return services.AddScoped<FilePrices>().AddHostedService<FilePricesWorker>();
    }

    private static void Configure(HttpClient client)
    {
        client.Timeout = RequestTimeout;
        client.MaxResponseContentBufferSize = MaxResponseBytes;
    }

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
