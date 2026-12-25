using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Shared.Settings;

/// <summary>The settings every service has.</summary>
public sealed record ServiceSettings(
    string ServiceName,
    int HttpPort,
    int ManagementPort,
    LogLevel LogLevel,
    int ShutdownTimeoutSeconds,
    IReadOnlyList<IPNetwork> TrustedProxies,
    Uri? OtlpEndpoint)
{
    /// <summary>Loopback and the private ranges, IPv4 and IPv6.</summary>
    public const string PrivateNetworks =
        "127.0.0.0/8,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16,::1/128,fc00::/7";

    public static ServiceSettings Read(string serviceName, IConfiguration configuration)
    {
        var reader = new SettingsReader(configuration);
        var settings = new ServiceSettings(
            serviceName,
            reader.WholeNumber("DISHPATCH_HTTP_PORT", 8080, 1, 65535),
            reader.WholeNumber("DISHPATCH_MANAGEMENT_PORT", 8081, 1, 65535),
            reader.Choice("DISHPATCH_LOG_LEVEL", LogLevel.Information),
            reader.WholeNumber("DISHPATCH_SHUTDOWN_TIMEOUT_SECONDS", 25, 1, 300),
            reader.Networks("DISHPATCH_TRUSTED_PROXIES", PrivateNetworks),
            reader.OptionalHttpUrl("OTEL_EXPORTER_OTLP_ENDPOINT"));
        reader.Require(
            settings.HttpPort != settings.ManagementPort,
            "DISHPATCH_HTTP_PORT and DISHPATCH_MANAGEMENT_PORT must be different");
        reader.ThrowIfInvalid();
        return settings;
    }
}
