using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace Dishpatch.Testing;

/// <summary>
/// A browser's live connection: WebSockets without the negotiation, and it comes back by itself.
/// SignalR's automatic reconnect is not enough for that: it gives up when the server ends a
/// connection because it could not set it up.
/// </summary>
public sealed class LiveClient : IAsyncDisposable
{
    private readonly HubConnection _connection;
    private bool _disposed;
    private int _ready;

    public LiveClient(string url, Func<string?> token, HttpTransportType transport = HttpTransportType.WebSockets)
    {
        _connection = new HubConnectionBuilder()
            .WithUrl(url.TrimEnd('/') + "/api/hubs/live", options =>
            {
                options.Transports = transport;
                options.SkipNegotiation = transport == HttpTransportType.WebSockets;
                options.AccessTokenProvider = () => Task.FromResult(token());
            })
            .Build();
        _connection.On("Ready", () => { Interlocked.Increment(ref _ready); });
        _connection.On<JsonElement>("OrderChanged", Changes.Enqueue);
        _connection.Closed += async _ =>
        {
            while (!_disposed)
            {
                await Task.Delay(200);
                try
                {
                    await _connection.StartAsync();
                    return;
                }
#pragma warning disable CA1031 // Whatever it was, a browser tries again.
                catch (Exception)
#pragma warning restore CA1031
                {
                    // The next try comes.
                }
            }
        };
    }

    public ConcurrentQueue<JsonElement> Changes { get; } = new();

    /// <summary>How often the server has said that it tells every change from now on.</summary>
    public int Ready => Volatile.Read(ref _ready);

    /// <summary>One try. Later losses are repaired in the background.</summary>
    public async Task Start()
    {
        await _connection.StartAsync(TestContext.Current.CancellationToken);
        await Eventually.True(() => Ready > 0, seconds: 30);
    }

    public bool Heard(Guid order, string status) => Changes.Any(change =>
        change.GetProperty("orderId").GetGuid() == order && change.GetProperty("status").GetString() == status);

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        return _connection.DisposeAsync();
    }
}
