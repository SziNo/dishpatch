using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using Dishpatch.Shared.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Shared.Faults;

/// <summary>
/// The failures that are switched on in this service, on purpose. Without DISHPATCH_FAULTS_ENABLED
/// the file is not even read, and every question is answered with "no".
/// </summary>
public sealed partial class FaultSwitch : BackgroundService
{
    private static readonly Meter s_meter = new("Dishpatch.Faults");
    private static readonly TimeSpan s_interval = TimeSpan.FromSeconds(2);

    private readonly string? _path;
    private readonly string _service;
    private readonly ILogger<FaultSwitch> _logger;
    private string? _seen;
    private volatile Dictionary<string, (Fault Fault, long Since)> _active = [];

    public FaultSwitch(FaultSettings settings, ServiceSettings service, ILogger<FaultSwitch> logger)
    {
        (_path, _service, _logger) = (settings.Path, service.ServiceName, logger);
        if (Enabled)
        {
            s_meter.CreateObservableGauge("dishpatch.faults.active", Measure, description: "1 while a fault is switched on in this service");
        }
    }

    /// <summary>The master switch.</summary>
    public bool Enabled => _path is not null;

    /// <summary>The fault as it is at this moment: one that grows is weaker at first, and one that comes and goes can be away.</summary>
    public Fault? Active(string name) =>
        _active.TryGetValue(name, out var active) ? active.Fault.After(Stopwatch.GetElapsedTime(active.Since)) : null;

    /// <summary>The fault is on, and its share hits this call.</summary>
    public bool Hits(string name, [NotNullWhen(true)] out Fault? fault)
    {
        fault = Active(name);
#pragma warning disable CA5394 // A simulation, not a secret.
        return fault is not null && Random.Shared.NextDouble() < (fault.Share ?? 1);
#pragma warning restore CA5394
    }

    /// <summary>Before the first request: a service that starts with a fault has it from the start.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (Enabled)
        {
            Read();
        }

        return base.StartAsync(cancellationToken);
    }

    /// <summary>
    /// Reads the file again and again and compares it. A file watcher would miss changes: Kubernetes
    /// changes a ConfigMap by turning a link to another folder.
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (Enabled && !stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(s_interval, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Read();
        }
    }

    private void Read()
    {
        string? text = null;
        var problem = "the file cannot be read";
        try
        {
            text = File.ReadAllText(_path!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Perhaps it is just being replaced. The next look comes soon.
        }

        if (text == _seen)
        {
            return;
        }

        _seen = text; // also when it is wrong: one line in the log is enough
        try
        {
            if (text is not null)
            {
                Switch(FaultFile.Parse(text, _service));
                return;
            }
        }
        catch (FormatException exception)
        {
            problem = exception.Message;
        }

        // The faults stay as they are: half of a change would be an experiment that nobody asked for.
        NotTaken(_logger, problem);
    }

    private void Switch(IReadOnlyDictionary<string, Fault> next)
    {
        var before = _active;
        // One that has not changed goes on, and does not begin again.
        _active = next.ToDictionary(
            fault => fault.Key,
            fault => before.TryGetValue(fault.Key, out var old) && old.Fault == fault.Value ? old : (fault.Value, Stopwatch.GetTimestamp()));
        foreach (var (name, _) in before.Where(fault => !next.ContainsKey(fault.Key)))
        {
            Off(_logger, name);
        }

        foreach (var (name, fault) in next.Where(fault => fault.Value != before.GetValueOrDefault(fault.Key).Fault))
        {
            On(_logger, name, fault.ToString());
        }
    }

    private IEnumerable<Measurement<int>> Measure()
    {
        var active = _active;
        return FaultCatalog.All
            .Where(entry => entry.Value.Service == _service || active.ContainsKey(entry.Key))
            .Select(entry => new Measurement<int>(Active(entry.Key) is not null ? 1 : 0, new KeyValuePair<string, object?>("fault", entry.Key)));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fault {Fault} is on ({Settings})")]
    private static partial void On(ILogger logger, string fault, string settings);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fault {Fault} is off")]
    private static partial void Off(ILogger logger, string fault);

    [LoggerMessage(Level = LogLevel.Error, Message = "The fault file was not taken, and nothing has changed: {Reason}")]
    private static partial void NotTaken(ILogger logger, string reason);
}

/// <param name="Path">The fault file; null when faults are not allowed here.</param>
public sealed record FaultSettings(string? Path)
{
    internal static FaultSettings Read(SettingsReader reader, string service)
    {
        if (!reader.Flag("DISHPATCH_FAULTS_ENABLED"))
        {
            return new FaultSettings((string?)null);
        }

        const string Name = "DISHPATCH_FAULTS_FILE";
        var set = reader.Required(Name);
        var path = set.Length > 0 ? reader.OptionalFile(Name) : null;
        if (path is not null && File.Exists(path))
        {
            try
            {
                FaultFile.Parse(File.ReadAllText(path), service);
            }
            catch (FormatException exception)
            {
                reader.Require(false, $"{Name} is wrong: {exception.Message}");
            }
        }

        return new FaultSettings(path);
    }
}
