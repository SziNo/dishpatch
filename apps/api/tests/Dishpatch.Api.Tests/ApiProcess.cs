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

    private ApiProcess(Process process) => _process = process;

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
    /// <returns>The process and a client of its management port.</returns>
    public static async Task<(ApiProcess Api, HttpClient Management)> Serve(
        Dictionary<string, string> settings, CancellationToken cancel)
    {
        var (http, management) = (FreePort(), FreePort());
        settings["DISHPATCH_HTTP_PORT"] = $"{http}";
        settings["DISHPATCH_MANAGEMENT_PORT"] = $"{management}";
        var api = Start([], settings);
        var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{management}") };
        for (var attempt = 0; attempt < 100 && !api._process.HasExited; attempt++)
        {
            try
            {
                using var response = await client.GetAsync("/healthz", cancel);
                return (api, client);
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
        if (!_process.HasExited)
        {
            _process.Kill();
            await _process.WaitForExitAsync();
        }

        _process.Dispose();
    }

    private static ApiProcess Start(string[] arguments, IReadOnlyDictionary<string, string> settings)
    {
        var start = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "Dishpatch.Api.dll"), .. arguments])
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
