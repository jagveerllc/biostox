using Biostox.Application.Workspaces;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.SignIn;
using Microsoft.Extensions.DependencyInjection;

namespace Biostox.Infrastructure.Workspaces;

public static class WorkspacesServiceCollectionExtensions
{
    /// <summary>People and their workspaces, kept in step with Accounts.</summary>
    public static IServiceCollection AddBiostoxWorkspaces(this IServiceCollection services)
    {
        services.AddScoped<ISignInStore, SignInStore>();
        services.AddScoped<IWorkspaceStore, WorkspaceStore>();
        services.AddScoped<WorkspaceAccess>();
        services.AddScoped<WorkspaceEraser>();
        services.AddScoped<IAccountEraser, AccountEraser>();
        services.AddScoped<ITeamEraser, TeamEraser>();
        return services;
    }
}
