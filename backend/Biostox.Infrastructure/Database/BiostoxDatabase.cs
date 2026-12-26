using Biostox.Application.Catalogs;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Markets;
using Biostox.Infrastructure.Intelligence;
using Biostox.Infrastructure.Workspaces;
using Jagveer.Platform.Runtime.Database;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Biostox.Infrastructure.Database;

public static class BiostoxDatabase
{
    /// <summary>Every context. They share one database, so no table is in two of them.</summary>
    public static IServiceCollection AddBiostoxDatabase(this IServiceCollection services, IConfiguration configuration) => services
        .AddDatabase<WorkspacesDbContext>(configuration, Postgres<WorkspacesDbContext>)
        .AddDatabase<IntelligenceDbContext>(configuration, Postgres<IntelligenceDbContext>);

    public static void Postgres<TContext>(NpgsqlDbContextOptionsBuilder postgres) => postgres
        .MigrationsHistoryTable($"__EFMigrationsHistory_{typeof(TContext).Name}")
        .EnableRetryOnFailure(3, TimeSpan.FromSeconds(5), null);

    /// <summary>After the migrations: the bundled records, the issuers an operator set, and the bundled catalogs.</summary>
    public static async Task ImportAsync(IServiceProvider services, CancellationToken ct)
    {
        await InScopeAsync<ISeedImporter>(services, importer => importer.ImportAsync(ct));
        await InScopeAsync<IConfiguredIssuers>(services, issuers => issuers.ApplyAsync(ct));
        await InScopeAsync<ICatalogSeedImporter>(services, importer => importer.ImportAsync(ct));
    }

    private static async Task InScopeAsync<T>(IServiceProvider services, Func<T, Task> run) where T : notnull
    {
        await using var scope = services.CreateAsyncScope();
        await run(scope.ServiceProvider.GetRequiredService<T>());
    }
}
