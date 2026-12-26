using Biostox.Application.Explore;
using Biostox.Application.Explore.Names;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Explore.Store;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Biostox.Infrastructure.Intelligence;

public static class ExploreServiceCollectionExtensions
{
    /// <summary>
    /// The development store: Explore's reader and handlers' helpers, the writer and issuer
    /// directory ingestion uses, the bundled collection and its importer, and the default source registry (an
    /// ingestion registration after this one replaces it).
    /// </summary>
    public static IServiceCollection AddBiostoxExplore(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<SeedCollection>();
        services.AddScoped<ISeedImporter, SeedImporter>();
        services.AddScoped<IDevelopmentWriter, DevelopmentWriter>();
        services.AddScoped<IIssuerDirectory, IssuerDirectory>();
        services.AddScoped<SubjectNameJoiner>();
        services.AddScoped<ISubjectNameSuggestionStore, SubjectNameSuggestionStore>();
        services.AddScoped<IExploreReader, ExploreReader>();
        services.AddSingleton<ExploreMetricsCache>();
        services.AddScoped<IExploreMetricsReader, ExploreMetricsReader>();
        services.AddScoped<IQuarterReader, QuarterReader>();
        services.AddScoped<INearbyReader, NearbyReader>();
        services.AddScoped<ExploreFreshnessReader>();
        services.AddSingleton<IExploreSourceRegistry, BundledSourceRegistry>();
        return services;
    }
}
