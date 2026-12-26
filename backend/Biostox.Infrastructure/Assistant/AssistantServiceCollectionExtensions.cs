using Biostox.Application.Assistant;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Assistant;

public static class AssistantServiceCollectionExtensions
{
    /// <summary>
    /// The assistant: <c>Assistant:*</c> validated at startup, its threads and runs, the runner, and the
    /// queue, which runs turns and cleans up only in processes that serve the API (<paramref name="servesApi"/>).
    /// </summary>
    public static IServiceCollection AddBiostoxAssistant(this IServiceCollection services, IConfiguration configuration, bool servesApi)
    {
        services.AddOptions<AssistantOptions>().Bind(configuration.GetSection(AssistantOptions.SectionName)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<AssistantOptions>, AssistantOptionsValidator>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IAssistantStore, AssistantStore>();
        services.AddScoped<AssistantAccess>();
        services.AddScoped<AssistantRunner>();
        services.AddSingleton<AssistantQueue>();
        if (servesApi)
            services.AddHostedService(sp => sp.GetRequiredService<AssistantQueue>());
        return services;
    }
}
