using StackExchange.Redis;

namespace Dishpatch.Api.Caching;

/// <summary>The one connection to Valkey. It opens in the background: neither the start nor /readyz waits for it.</summary>
internal sealed partial class Valkey(CacheSettings settings, ILogger<Valkey> logger) : IHostedService, IAsyncDisposable
{
    private Task<ConnectionMultiplexer>? _connection;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _connection = Connect();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <exception cref="TimeoutException">The first connection is still being made.</exception>
    public async Task<IDatabase> Database()
    {
        var connection = _connection ?? throw new InvalidOperationException("Valkey is used before the start");
        return (await connection.WaitAsync(TimeSpan.FromMilliseconds(500))).GetDatabase();
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await (await _connection).DisposeAsync();
        }
    }

    private async Task<ConnectionMultiplexer> Connect()
    {
        var connection = await ConnectionMultiplexer.ConnectAsync(settings.Options("dishpatch-api"));
        connection.ConnectionFailed += (_, failure) => Lost(logger, failure.FailureType);
        connection.ConnectionRestored += (_, _) => Restored(logger);
        if (!connection.IsConnected)
        {
            Lost(logger, ConnectionFailureType.UnableToConnect);
        }

        return connection;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No connection to Valkey ({Reason}). Menus come from the database")]
    private static partial void Lost(ILogger logger, ConnectionFailureType reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "The connection to Valkey is back")]
    private static partial void Restored(ILogger logger);
}
