using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Dishpatch.Testing;

/// <summary>A load balancer: gives each new connection to the next service that takes it. It knows no sessions.</summary>
public sealed class TestProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Uri[] _services;
    private readonly ConcurrentDictionary<CancellationTokenSource, bool> _open = new();
    private int _next;
    private volatile bool _cut;

    public TestProxy(params ServiceProcess[] services)
        : this([.. services.Select(service => service.Http.BaseAddress!)])
    {
    }

    public TestProxy(params Uri[] services)
    {
        _services = services;
        _listener.Start();
        _ = Accept();
    }

    public string Url => $"http://127.0.0.1:{Port}";

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>The network is gone: the open connections break, and new ones too.</summary>
    public async Task Cut()
    {
        _cut = true;
        await Task.WhenAll(_open.Keys.Select(connection => connection.CancelAsync()));
    }

    public void Mend() => _cut = false;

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
        if (_cut)
        {
            return;
        }

        using var connection = new CancellationTokenSource();
        _open[connection] = true;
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
                await await Task.WhenAny(near.CopyToAsync(far, connection.Token), far.CopyToAsync(near, connection.Token));
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException)
            {
                // One side has gone, or the proxy was cut.
            }
            finally
            {
                _open.TryRemove(connection, out var _);
            }

            return;
        }
    }
}
