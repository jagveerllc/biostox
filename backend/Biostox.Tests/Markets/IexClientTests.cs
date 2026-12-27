using Biostox.Application.Markets;
using Biostox.Infrastructure.Iex;
using FluentAssertions;
using Jagveer.Platform.Runtime.Outbound;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Biostox.Tests.Markets;

public sealed class IexClientTests
{
    [Fact]
    public async Task FilesComeFromThePublicInternetOnly()
    {
        using var services = new ServiceCollection().AddOutbound(new ConfigurationBuilder().Build()).BuildServiceProvider();
        var iex = new IexClient(services.GetRequiredService<IHttpClientFactory>(), Options.Create(new IexOptions { BaseUrl = "https://127.0.0.1:1" }));

        var read = () => iex.LastTradesAsync(new(2026, 11, 24), new HashSet<string> { "ABBV" }, default);

        (await read.Should().ThrowAsync<HttpRequestException>()).WithInnerException<OutboundException>().WithMessage("*public internet*");
    }
}
