using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Dishpatch.Testing;

/// <summary>The real program in its own process: its command line, environment, output and exit code.</summary>
public sealed class ServiceProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _output = new();
    private bool _disposed;
    private bool _started;

    private ServiceProcess(Process process) => _process = process;

    /// <summary>Clients of the two ports, when it serves.</summary>
    public HttpClient Http { get; private set; } = new();

    public HttpClient Management { get; private set; } = new();

    public string Output
    {
        get
        {
            lock (_output)
            {
                return _output.ToString();
            }
        }
    }

    /// <summary>Runs a command to its end.</summary>
    public static async Task<(int ExitCode, string Output)> Run(
        string program, string command, IReadOnlyDictionary<string, string> settings, CancellationToken cancel)
    {
        await using var service = Start(program, [command], settings);
        await service._process.WaitForExitAsync(cancel);
        return (service._process.ExitCode, service.Output);
    }

    /// <summary>Starts a service and waits until it is alive.</summary>
    public static async Task<ServiceProcess> Serve(
        string program, IReadOnlyDictionary<string, string> settings, CancellationToken cancel)
    {
        for (var attempt = 1; ; attempt++)
        {
            var service = await TryServe(program, settings, cancel);
            if (service._started)
            {
                return service;
            }

            await service.DisposeAsync();
            // Many programs start at once, and another one can be quicker to take the free port.
            if (attempt == 3 || !service.Output.Contains("address already in use", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The service did not start:\n" + service.Output);
            }
        }
    }

    private static async Task<ServiceProcess> TryServe(
        string program, IReadOnlyDictionary<string, string> settings, CancellationToken cancel)
    {
        var (http, management) = (FreePort(), FreePort());
        var service = Start(program, [], new Dictionary<string, string>(settings)
        {
            ["DISHPATCH_HTTP_PORT"] = $"{http}",
            ["DISHPATCH_MANAGEMENT_PORT"] = $"{management}",
        });
        service.Http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{http}") };
        service.Management = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{management}") };
        // Its own log says it, not an answer on the port: that could come from another program.
        for (var wait = 0; wait < 400 && !service._started && !service._process.HasExited; wait++)
        {
            await Task.Delay(50, cancel);
            service._started = service.Output.Contains("Application started", StringComparison.Ordinal);
        }

        return service;
    }

    /// <summary>The value of the one line with this name and these labels; 0 when there is none yet.</summary>
    public async Task<double> Metric(string name, string labels = "")
    {
        var metrics = await Management.GetStringAsync("/metrics", TestContext.Current.CancellationToken);
        var lines = metrics.Split('\n')
            .Where(line => Regex.IsMatch(line, $"^{name}[{{ ]") && line.Contains(labels, StringComparison.Ordinal))
            .ToList();
        return lines.Count == 0 ? 0 : double.Parse(Assert.Single(lines).Split("} ")[1].Split(' ')[0], CultureInfo.InvariantCulture);
    }

    /// <summary>SIGTERM, like Kubernetes. Returns the exit code.</summary>
    public async Task<int> Terminate()
    {
        using var kill = Process.Start("kill", ["-TERM", _process.Id.ToString(CultureInfo.InvariantCulture)]);
        await _process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return _process.ExitCode;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_process.HasExited)
        {
            _process.Kill();
            await _process.WaitForExitAsync();
        }

        Http.Dispose();
        Management.Dispose();
        _process.Dispose();
    }

    private static ServiceProcess Start(string program, string[] arguments, IReadOnlyDictionary<string, string> settings)
    {
        var start = new ProcessStartInfo("dotnet", [program, .. arguments])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var (name, value) in settings)
        {
            start.Environment[name] = value;
        }

        var service = new ServiceProcess(new Process { StartInfo = start });
        service._process.OutputDataReceived += service.Collect;
        service._process.ErrorDataReceived += service.Collect;
        service._process.Start();
        service._process.BeginOutputReadLine();
        service._process.BeginErrorReadLine();
        return service;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private void Collect(object sender, DataReceivedEventArgs line)
    {
        lock (_output)
        {
            _output.AppendLine(line.Data);
        }
    }
}
