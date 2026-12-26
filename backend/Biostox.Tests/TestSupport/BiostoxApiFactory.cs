using System.Net.Http.Headers;
using Biostox.Application.Workspaces;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.SignIn;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Biostox.Tests.TestSupport;

/// <summary>
/// Hosts the real API in memory, with <see cref="TestAccounts"/> in place of Accounts. Settings are applied with
/// <c>UseSetting</c> so Program.cs sees them while it registers services. Without a <paramref name="database"/>, people
/// and workspaces are in memory and nothing else is stored.
/// </summary>
public sealed class BiostoxApiFactory(
    Dictionary<string, string?>? settings = null,
    Action<IServiceCollection>? configureServices = null,
    TemporaryDatabase? database = null,
    string environment = "Testing") : WebApplicationFactory<Program>
{
    public TestAccounts Accounts { get; } = new();

    public InMemoryPeople People { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing" (the default) skips appsettings.Development.json, so tests see the shipped defaults.
        // "Development" builds the host as `dotnet run` does, validating every service.
        builder.UseEnvironment(environment);
        builder.UseSetting("Database:Migrate", database is null ? "skip" : "startup");
        builder.UseSetting("ConnectionStrings:Database",
            database?.ConnectionString ?? "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused");
        foreach (var (key, value) in TestAccounts.Settings.Concat(settings ?? []))
            builder.UseSetting(key, value);

        builder.ConfigureTestServices(services =>
        {
            // Its timer would keep each stopped app in memory for two minutes.
            services.ConfigureHttpClientDefaults(http => http.SetHandlerLifetime(Timeout.InfiniteTimeSpan));
            services.AddHttpClient("accounts").ConfigurePrimaryHttpMessageHandler(() => Accounts);
            if (database is null)
                services.AddSingleton<IWorkspaceStore>(People).AddSingleton<ISignInStore>(People).AddSingleton<IDeletedAccounts>(People)
                    .RemoveAll<KnownWorkspaces>();
            configureServices?.Invoke(services);
        });
    }

    /// <summary>
    /// A client with an access token for <paramref name="name"/> (<c>user|ada</c> for Ada), whose workspaces are their
    /// Personal one (slug <c>ada</c>) and <paramref name="teams"/>.
    /// </summary>
    public HttpClient SignedIn(string name = "Ada", params ClaimWorkspace[] teams) =>
        With(Accounts.Token(name, ClaimWorkspace.Claim([ClaimWorkspace.Personal(name), .. teams])));

    /// <summary>Someone signs in now, so that what their token says is stored.</summary>
    public async Task<HttpClient> SignInAsync(string name, params ClaimWorkspace[] teams)
    {
        var client = SignedIn(name, teams);
        (await client.GetAsync("/api/workspaces")).EnsureSuccessStatusCode();
        return client;
    }

    /// <summary>A client with an access token, an API key or an assistant's token.</summary>
    public HttpClient With(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>As if ten minutes had passed: the next use of a key asks Accounts again.</summary>
    public void ForgetAnswers() => ((MemoryCache)Services.GetRequiredService<IMemoryCache>()).Clear();
}
