using System.Text.Json.Serialization;
using Biostox.Api;
using Biostox.Api.Endpoints;
using Biostox.Api.Mcp;
using Biostox.Api.Startup;
using Biostox.Application.Assistant;
using Biostox.Application.Catalogs;
using Biostox.Application.Follows;
using Biostox.Application.Markets;
using Biostox.Application.Workspaces;
using Biostox.Infrastructure.Assistant;
using Biostox.Infrastructure.Catalogs;
using Biostox.Infrastructure.Database;
using Biostox.Infrastructure.Follows;
using Biostox.Infrastructure.Ingestion;
using Biostox.Infrastructure.Intelligence;
using Biostox.Infrastructure.MarketData;
using Biostox.Infrastructure.Programs;
using Biostox.Infrastructure.Tools;
using Biostox.Infrastructure.Workspaces;
using Jagveer.Platform.Runtime;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Ai;
using Jagveer.Platform.Runtime.Channels;
using Jagveer.Platform.Runtime.Database;
using Jagveer.Platform.Runtime.Email;
using Jagveer.Platform.Runtime.Handlers;
using Jagveer.Platform.Runtime.Hosting;
using Jagveer.Platform.Runtime.Keys;
using Jagveer.Platform.Runtime.Outbound;
using Jagveer.Platform.Runtime.Problems;
using Jagveer.Platform.Runtime.RateLimits;
using Jagveer.Platform.Runtime.Settings;
using MediatR;
using Microsoft.Extensions.Options;

if (args is ["--administration-manifest", var id])
{
    if (!InstanceNames.IsValid(id, "biostox")) throw new ArgumentException("Invalid instance ID.");
    await Console.OpenStandardOutput().WriteAsync(AdministrationEndpoints.Manifest(id));
    return;
}

if (args is ["--healthcheck" or "--wait-for-api", ..])
{
    Environment.ExitCode = await ContainerProbe.RunAsync(args);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var (services, config) = (builder.Services, builder.Configuration);

// The chart mounts config.extraAppSettings here: nested values such as Logging. It wins over everything else.
config.AddJsonFile(Path.Combine(builder.Environment.ContentRootPath, "config", "appsettings.extra.json"), optional: true);

// An access token lists the person's workspaces, about 12 KB for 50 of them. Kestrel allows 32 KB for all headers.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestHeadersTotalSize = 64 * 1024);

var role = config.GetValue("App:Role", AppRole.Api);
var instance = InstanceConfigurationReader.ReadProduct(config, "biostox", "apiKeys", "mcp", "connectors", "assistant");
var name = instance.Instance.Name ?? "Biostox";
services.AddSingleton(instance);
services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
services.AddEndpointsApiExplorer().AddSwaggerGen();

services.AddBiostoxDatabase(config);
services.AddBiostoxExplore();
services.AddBiostoxCatalogs(config);
services.AddOutbound(config).AddBiostoxMarketData(config, role.RunsWorker());
if (await builder.MigrateOnlyAsync(BiostoxDatabase.ImportAsync)) return;

services
    .AddHosting<WorkspacesDbContext>(config)
    .AddProblems()
    .AddHandlers(typeof(ListWorkspaces).Assembly)
    .AddAccounts<WorkspacesDbContext>(config, "biostox")
    .AddPurchases(config, part => part == StartAssistantTurn.Part)
    .AddAppSecret(config)
    .AddChannels<WorkspacesDbContext>()
    .AddRateLimits(config);
services
    .AddSignIn()
    .AddApiKeys<ApiKeyRules>(ApiKeyRules.Prefix, ApiKeyRules.Scopes)
    .AddConnections<AssistantAdmission>(name, instance.Enabled("connectors"), AssistantAdmission.Permissions);
services.AddScoped<AgentCallers>();

services.AddBiostoxWorkspaces();
services.AddPrograms();
services.AddBiostoxIngestion(config, role.RunsWorker());
services.AddBiostoxFollows();
services.AddOptions<AdministrationOptions>().Bind(config.GetSection("Administration")).ValidateOnStart();
services.AddSingleton<IValidateOptions<AdministrationOptions>, AdministrationOptionsValidator>();
services.AddScoped<ICurationStore, CurationStore>().AddScoped<CurationAccess>();
services.AddOptions<CatalogsOptions>().PostConfigure<IOptions<AdministrationOptions>>((catalogs, administration) =>
{
    if (administration.Value.Enabled) catalogs.Curators = [];
});
services.AddHttpContextAccessor();
services.AddScoped<CatalogAccess>().AddScoped<ICatalogCurators>(provider =>
{
    var admin = provider.GetRequiredService<IOptions<AdministrationOptions>>().Value;
    return admin.Enabled
        ? new AdministrationEndpoints.DelegatedCurators(provider.GetRequiredService<IHttpContextAccessor>(), admin)
        : new CatalogCurators(provider.GetRequiredService<IOptions<CatalogsOptions>>());
});
services.AddBiostoxTools(config);
services.AddAi(config);
services.AddBiostoxAssistant(config, role.ServesApi());
services.AddBiostoxCompanyFacts(config, role.RunsWorker());
services.AddBiostoxMcp(instance);
if (role.RunsWorker())
    services.AddFilePrices().AddAccountsWorker<WorkspacesDbContext>().AddDigests<WorkspacesDbContext, DigestWriter>()
        .AddChannelWorker<WorkspacesDbContext>().AddHostedService<BriefingWorker>();

var app = builder.Build();
if (role.ServesApi()) await app.MigrateAtStartAsync(BiostoxDatabase.ImportAsync);
app.LogOptionalIntegrations();

app.UseHosting();
app.UseProblems();
app.MapHealth();
if (role.ServesApi())
{
    if (app.Environment.IsDevelopment()) app.UseSwagger().UseSwaggerUI();
    var delegated = app.Services.GetRequiredService<IOptions<AdministrationOptions>>().Value.Enabled;
    if (delegated) app.UseAdministration(instance.Instance.Id);
    app.UseAccounts();
    app.Use(AgentCallers.RequireAsync);
    app.MapConnections();
    app.MapConfig("Biostox", instance, provider => new
    {
        ai = new { models = provider.GetRequiredService<AiModels>().Offered },
        marketData = provider.GetRequiredService<MarketDataSettings>().Configured
    });
    if (instance.Enabled("mcp")) app.MapMcpEndpoints();

    app.MapGroup("/api").MapPublicAlertEndpoints();
    app.MapApiKeys();
    app.MapSettings();
    var api = app.MapGroup("/api").RequireAuthorization();
    api.MapPeopleEndpoints(delegated);
    if (!delegated) api.MapCurationEndpoints();

    var workspace = api.MapGroup("/workspaces/{slug}");
    workspace.MapExploreEndpoints();
    workspace.MapProgramEndpoints();
    workspace.MapFollowEndpoints();
    workspace.MapMarketEndpoints();
    workspace.MapCatalogEndpoints();
    workspace.MapAssistantEndpoints();
    workspace.MapAlertEndpoints();
    workspace.MapBriefingEndpoints();
    workspace.MapNoteEndpoints();
    workspace.MapWorkspaceExport();
}

app.Run();
