using Biostox.Application.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Tools;

public static class ToolsServiceCollectionExtensions
{
    /// <summary>
    /// The tool layer that MCP and the assistant share: every tool, scoped like the queries and
    /// commands it sends, and <see cref="IToolRegistry"/>. <c>Tools:*</c> is validated at startup.
    /// </summary>
    public static IServiceCollection AddBiostoxTools(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ToolsOptions>().Bind(configuration.GetSection(ToolsOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<ToolsOptions>, ToolsOptionsValidator>();
        services.AddScoped<ToolServices>();

        // Register tools in the order shown by MCP.
        services.AddScoped<IBiostoxTool, SearchDevelopmentsTool>();
        services.AddScoped<IBiostoxTool, GetDevelopmentTool>();
        services.AddScoped<IBiostoxTool, ListStructuresTool>();
        services.AddScoped<IBiostoxTool, SearchSubjectsTool>();
        services.AddScoped<IBiostoxTool, LandscapeTool>();
        services.AddScoped<IBiostoxTool, FundingTool>();
        services.AddScoped<IBiostoxTool, QuarterTool>();
        services.AddScoped<IBiostoxTool, NearbyTrialsTool>();
        services.AddScoped<IBiostoxTool, ListPlacesTool>();
        services.AddScoped<IBiostoxTool, ListCompaniesTool>();
        services.AddScoped<IBiostoxTool, GetCompanyTool>();
        services.AddScoped<IBiostoxTool, UpcomingReadoutsTool>();
        services.AddScoped<IBiostoxTool, SearchCatalogTool>();
        services.AddScoped<IBiostoxTool, GetCatalogItemTool>();
        services.AddScoped<IBiostoxTool, WhatsNewTool>();
        services.AddScoped<IBiostoxTool, ListFollowsTool>();
        services.AddScoped<IBiostoxTool, FollowTool>();
        services.AddScoped<IBiostoxTool, UnfollowTool>();
        services.AddScoped<IBiostoxTool, ListSavedViewsTool>();
        services.AddScoped<IBiostoxTool, GetSourcesTool>();
        services.AddScoped<IBiostoxTool, ListProgramsTool>();
        services.AddScoped<IBiostoxTool, GetProgramTool>();
        services.AddScoped<IBiostoxTool, ExploreMetricsTool>();
        services.AddScoped<IBiostoxTool, CompareCompaniesTool>();
        services.AddScoped<IBiostoxTool, TodayTool>();
        services.AddScoped<IBiostoxTool, ExportResearchTool>();
        services.AddScoped<IBiostoxTool, ReviewItemTool>();
        services.AddScoped<IBiostoxTool, SaveViewTool>();

        services.AddScoped<IToolRegistry, ToolRegistry>();
        return services;
    }
}
