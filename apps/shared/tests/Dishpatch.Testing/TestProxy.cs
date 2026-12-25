using System.Net;
using System.Net.Sockets;

namespace Dishpatch.Testing;

/// <summary>A load balancer: gives each new connection to the next service that takes it. It knows no sessions.</summary>
public sealed class TestProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Uri[] _services;
    private int _next;

    public TestProxy(params ServiceProcess[] services)
    {
        _services = [.. services.Select(service => service.Http.BaseAddress!)];
        _listener.Start();
        _ = Accept();
    }

    public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Dispose();
        _stop.Dispose();
    }

    private async Task Accept()
    {
        try
        {
            while (true)
            {
                _ = Forward(await _listener.AcceptTcpClientAsync(_stop.Token));
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // The test is over.
        }
    }

    private async Task Forward(TcpClient client)
    {
        using var _ = client;
        for (var attempt = 0; attempt < _services.Length; attempt++)
        {
            var service = _services[(uint)Interlocked.Increment(ref _next) % _services.Length];
            using var target = new TcpClient();
            try
            {
                await target.ConnectAsync(service.Host, service.Port);
            }
            catch (SocketException)
            {
                continue;
            }

            try
            {
                var (near, far) = (client.GetStream(), target.GetStream());
                await Task.WhenAny(near.CopyToAsync(far), far.CopyToAsync(near));
            }
            catch (IOException)
            {
                // One side has gone.
            }

            return;
        }
    }
}
