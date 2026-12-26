using Biostox.Application.Catalogs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Catalogs;

public static class CatalogServiceCollectionExtensions
{
    /// <summary>
    /// Catalogs: <c>Catalogs:*</c> settings, the bundled entries and their importer, the entry and
    /// suggestion stores, and the writer and EDAM vocabulary the bio.tools source uses. The host registers
    /// <see cref="CatalogAccess"/> and <see cref="ICatalogCurators"/>, which need Accounts.
    /// </summary>
    public static IServiceCollection AddBiostoxCatalogs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CatalogsOptions>().Bind(configuration.GetSection(CatalogsOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<CatalogsOptions>, CatalogsOptionsValidator>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<CatalogSeed>();
        services.AddSingleton<BioToolsVocabulary>();
        services.AddScoped<ICatalogWriter, CatalogWriter>();
        services.AddScoped<ICatalogSeedImporter, CatalogSeedImporter>();
        services.AddScoped<ICatalogStore, CatalogStore>();
        services.AddScoped<ICatalogSuggestionStore, CatalogSuggestionStore>();
        return services;
    }
}
