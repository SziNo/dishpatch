using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Dishpatch.Api.Tests;

/// <summary>The real program in its own process: its command line, environment, output and exit code.</summary>
internal sealed class ApiProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly StringBuilder _output = new();
    private bool _disposed;

    private ApiProcess(Process process) => _process = process;

    /// <summary>Clients of the two ports, when the API is served.</summary>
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
        string command, IReadOnlyDictionary<string, string> settings, CancellationToken cancel)
    {
        await using var api = Start([command], settings);
        await api._process.WaitForExitAsync(cancel);
        return (api._process.ExitCode, api.Output);
    }

    /// <summary>Starts the API and waits until it is alive.</summary>
    /// <param name="program">Another service's program, instead of the API.</param>
    public static async Task<ApiProcess> Serve(
        IReadOnlyDictionary<string, string> settings, CancellationToken cancel, string? program = null)
    {
        var (http, management) = (FreePort(), FreePort());
        var api = Start([], new Dictionary<string, string>(settings)
        {
            ["DISHPATCH_HTTP_PORT"] = $"{http}",
            ["DISHPATCH_MANAGEMENT_PORT"] = $"{management}",
        }, program);
        api.Http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{http}") };
        api.Management = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{management}") };
        for (var attempt = 0; attempt < 100 && !api._process.HasExited; attempt++)
        {
            try
            {
                using var response = await api.Management.GetAsync("/healthz", cancel);
                return api;
            }
            catch (HttpRequestException)
            {
                await Task.Delay(100, cancel);
            }
        }

        await api.DisposeAsync();
        throw new InvalidOperationException("The API did not start:\n" + api.Output);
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

    private static ApiProcess Start(string[] arguments, IReadOnlyDictionary<string, string> settings, string? program = null)
    {
        var start = new ProcessStartInfo("dotnet", [program ?? Path.Combine(AppContext.BaseDirectory, "Dishpatch.Api.dll"), .. arguments])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var (name, value) in settings)
        {
            start.Environment[name] = value;
        }

        var api = new ApiProcess(new Process { StartInfo = start });
        api._process.OutputDataReceived += api.Collect;
        api._process.ErrorDataReceived += api.Collect;
        api._process.Start();
        api._process.BeginOutputReadLine();
        api._process.BeginErrorReadLine();
        return api;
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
