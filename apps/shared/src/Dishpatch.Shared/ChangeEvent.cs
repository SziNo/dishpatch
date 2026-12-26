using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Shared;

/// <summary>
/// What runs here, for the question "what changed?": the version and a short hash of the
/// configuration, as a log line at the start and as a metric.
/// </summary>
internal sealed partial class ChangeEvent : IHostedService
{
    private static readonly Meter s_meter = new("Dishpatch.Service");

    private readonly string _configuration;
    private readonly ILogger<ChangeEvent> _logger;

    public ChangeEvent(IConfiguration configuration, ILogger<ChangeEvent> logger)
    {
        (_configuration, _logger) = (Hash(configuration), logger);
        var (version, commit) = ServiceVersion.Current;
        s_meter.CreateObservableGauge(
            "dishpatch.build.info",
            () => new Measurement<int>(1, new("version", version), new("commit", commit), new("configuration", _configuration)),
            description: "Always 1; the labels say which version runs, with which configuration (a hash)");
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Started(_logger, ServiceVersion.Current.Version, ServiceVersion.Current.Commit, _configuration);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Every setting of ours, except two kinds. Secrets: a hash of a weak password can be guessed.
    /// Faults: the hash would tell whoever looks for the cause that there is an experiment.
    /// </summary>
    internal static string Hash(IConfiguration configuration)
    {
        var settings = configuration.AsEnumerable()
            .Where(setting => setting.Key.StartsWith("DISHPATCH_", StringComparison.Ordinal) || setting.Key.StartsWith("OTEL_", StringComparison.Ordinal))
            .Where(setting => !setting.Key.StartsWith("DISHPATCH_FAULTS_", StringComparison.Ordinal)
                && !setting.Key.Contains("PASSWORD", StringComparison.Ordinal)
                && !setting.Key.Contains("HEADERS", StringComparison.Ordinal)) // the exporter's can hold a token
            .Where(setting => !string.IsNullOrWhiteSpace(setting.Value)) // an empty one counts as not set
            .OrderBy(setting => setting.Key, StringComparer.Ordinal)
            .Select(setting => $"{setting.Key}={setting.Value}\n");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(settings))))[..12];
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Started: version {Version}, commit {Commit}, configuration {Configuration}")]
    private static partial void Started(ILogger logger, string version, string commit, string configuration);
}
