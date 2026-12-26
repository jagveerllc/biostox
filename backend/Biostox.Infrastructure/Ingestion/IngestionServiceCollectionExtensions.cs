using Biostox.Application.Explore;
using Biostox.Application.Explore.Store;
using Biostox.Application.Ingestion;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

public static class IngestionServiceCollectionExtensions
{
    /// <summary>
    /// Ingestion: its settings, <see cref="SourceClient"/> for every fetch from a source, the
    /// classifier and gazetteer, Explore's source registry built from the settings (registered after
    /// <c>AddBiostoxExplore</c>, so it replaces the bundled-only one), what
    /// <c>Ingestion:Ai</c> turns on, and, when <paramref name="runsWorker"/> and <c>Ingestion:Enabled</c>, the scheduler.
    /// </summary>
    public static IServiceCollection AddBiostoxIngestion(this IServiceCollection services, IConfiguration configuration, bool runsWorker)
    {
        services.AddOptions<IngestionOptions>().Bind(configuration.GetSection(IngestionOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<IngestionOptions>, IngestionOptionsValidator>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<SourceClient>();
        services.AddSingleton<IGazetteer, CensusGazetteer>();
        services.AddSingleton<IClassifier, RuleClassifier>();
        services.AddSingleton<IExploreSourceRegistry, IngestionSourceRegistry>();
        services.AddSingleton<IFilerDirectory, IssuerFilers>();
        services.AddSingleton<IStudyDirectory, StoredStudies>();
        services.AddSingleton<IDecisionDirectory, StoredDecisions>();
        services.AddSingleton<IngestionSources>();
        services.AddScoped<SourceLeases>();
        services.AddScoped<IngestionRunner>();
        services.AddScoped<Reclassifier>();

        services.AddScoped<IngestionAiBudget>();

        var section = configuration.GetSection(IngestionOptions.SectionName);
        if (section.GetValue("Ai:Enabled", false))
            services.AddScoped<DevelopmentEnricher>();
        if (section.GetValue("Ai:SuggestNames", false))
            services.AddScoped<SubjectNameSuggester>();
        if (runsWorker && section.GetValue(nameof(IngestionOptions.Enabled), true))
            services.AddHostedService<IngestionWorker>();
        return services;
    }
}
