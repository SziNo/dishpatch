using System.Net;
using Dishpatch.Shared.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Shared.Tests;

public class ServiceSettingsTests
{
    [Fact]
    public void Without_variables_the_defaults_follow_the_platform_contract()
    {
        var settings = Read();

        Assert.Equal(8080, settings.HttpPort);
        Assert.Equal(8081, settings.ManagementPort);
        Assert.Equal(25, settings.ShutdownTimeoutSeconds);
        Assert.Equal(LogLevel.Information, settings.LogLevel);
        Assert.Null(settings.OtlpEndpoint);
        Assert.Contains(settings.TrustedProxies, network => network.Contains(IPAddress.Parse("10.1.2.3")));
        Assert.DoesNotContain(settings.TrustedProxies, network => network.Contains(IPAddress.Parse("203.0.113.10")));
    }

    [Fact]
    public void An_empty_variable_counts_as_not_set() =>
        Assert.Equal(8080, Read(("DISHPATCH_HTTP_PORT", " ")).HttpPort);

    [Fact]
    public void Every_problem_is_reported_at_once_and_no_value_is_repeated()
    {
        var exception = Assert.Throws<SettingsException>(() => Read(
            ("DISHPATCH_HTTP_PORT", "wrong-value"),
            ("DISHPATCH_MANAGEMENT_PORT", "70000"),
            ("DISHPATCH_LOG_LEVEL", "wrong-value"),
            ("DISHPATCH_TRUSTED_PROXIES", "10.0.0.0/8,wrong-value"),
            ("OTEL_EXPORTER_OTLP_ENDPOINT", "wrong-value")));

        Assert.Collection(
            exception.Problems,
            problem => Assert.StartsWith("DISHPATCH_HTTP_PORT ", problem, StringComparison.Ordinal),
            problem => Assert.StartsWith("DISHPATCH_MANAGEMENT_PORT ", problem, StringComparison.Ordinal),
            problem => Assert.StartsWith("DISHPATCH_LOG_LEVEL ", problem, StringComparison.Ordinal),
            problem => Assert.StartsWith("DISHPATCH_TRUSTED_PROXIES ", problem, StringComparison.Ordinal),
            problem => Assert.StartsWith("OTEL_EXPORTER_OTLP_ENDPOINT ", problem, StringComparison.Ordinal));
        Assert.DoesNotContain("wrong-value", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("70000", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_two_ports_must_differ() =>
        Assert.Throws<SettingsException>(() => Read(("DISHPATCH_MANAGEMENT_PORT", "8080")));

    // Enum.TryParse would accept "3" as a level.
    [Theory]
    [InlineData("3")]
    [InlineData("Information,Debug")]
    public void A_log_level_is_a_name(string value) =>
        Assert.Throws<SettingsException>(() => Read(("DISHPATCH_LOG_LEVEL", value)));

    private static ServiceSettings Read(params (string Name, string Value)[] variables) =>
        ServiceSettings.Read("test", new ConfigurationBuilder()
            .AddInMemoryCollection(variables.ToDictionary(v => v.Name, v => (string?)v.Value))
            .Build());
}
