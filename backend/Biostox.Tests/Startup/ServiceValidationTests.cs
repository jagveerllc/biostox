using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Biostox.Tests.Startup;

/// <summary>
/// The Development host validates every registered service when it is built (<c>ValidateOnBuild</c>), so a scoped
/// service whose dependency is registered only in some configurations stops <c>dotnet run</c> before it listens.
/// Each case builds the host as <c>dotnet run</c> does, in one of the roles, which register different services.
/// </summary>
public sealed class ServiceValidationTests
{
    [Theory]
    [InlineData("all")]
    [InlineData("api")]
    [InlineData("worker")]
    public async Task TheDevelopmentHost_BuildsEveryService(string role)
    {
        // No background work: the host is only built, and its database is never opened.
        await using var factory = new BiostoxApiFactory(new() { ["App:Role"] = role, ["Ingestion:Enabled"] = "false" }, environment: "Development");

        var build = () => factory.Services.GetRequiredService<IServiceProvider>();

        build.Should().NotThrow();
    }
}
