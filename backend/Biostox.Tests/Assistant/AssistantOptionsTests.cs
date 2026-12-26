using Biostox.Application.Assistant;
using Biostox.Tests.TestSupport;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Biostox.Tests.Assistant;

public sealed class AssistantOptionsTests
{
    [Fact]
    public void The_default_settings_are_valid()
    {
        var options = new AssistantOptions();

        (options.RequestsPerHour, options.MaxModelCallsPerWorkspacePerDay).Should().Be((30, 500));
        new AssistantOptionsValidator().Validate(null, options).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(nameof(AssistantOptions.RequestsPerHour), 0)]
    [InlineData(nameof(AssistantOptions.MaxModelCallsPerWorkspacePerDay), -1)]
    public void Out_of_range_values_name_the_setting(string setting, int value)
    {
        var options = new AssistantOptions();
        typeof(AssistantOptions).GetProperty(setting)!.SetValue(options, value);

        var result = new AssistantOptionsValidator().Validate(null, options);

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain($"Assistant:{setting}");
    }

    [Fact]
    public void A_bad_setting_fails_startup()
    {
        using var factory = new BiostoxApiFactory(new Dictionary<string, string?> { ["Assistant:RequestsPerHour"] = "0" });

        var act = () => factory.CreateClient();

        act.Should().Throw<OptionsValidationException>().Which.Message.Should().Contain("Assistant:RequestsPerHour");
    }
}
