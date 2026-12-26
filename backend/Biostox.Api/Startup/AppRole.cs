namespace Biostox.Api.Startup;

/// <summary>What this process does (<c>App:Role</c>). One image has it all.</summary>
public enum AppRole
{
    /// <summary>Serves the API and applies migrations when it starts.</summary>
    Api,

    /// <summary>Health checks and the background work: sources, market data, and what Accounts says about people and Teams.</summary>
    Worker,

    /// <summary>Both in one process, for development and small installs.</summary>
    All
}

internal static class AppRoles
{
    public static bool ServesApi(this AppRole role) => role is AppRole.Api or AppRole.All;

    public static bool RunsWorker(this AppRole role) => role is AppRole.Worker or AppRole.All;
}
