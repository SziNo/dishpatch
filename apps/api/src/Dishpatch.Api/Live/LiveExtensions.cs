using System.Text.Json.Serialization;
using Dishpatch.Api.Caching;
using Microsoft.AspNetCore.Http.Connections;
using StackExchange.Redis;

namespace Dishpatch.Api.Live;

internal static class LiveExtensions
{
    public const string Path = "/api/hubs/live";

    public static void AddLive(this IServiceCollection services, CacheSettings valkey)
    {
        services.AddSingleton<LiveUpdates>();
        services.AddSignalR(options =>
            {
                options.MaximumReceiveMessageSize = 1024; // a client only sends the handshake and pings
                options.KeepAliveInterval = TimeSpan.FromSeconds(15); // proxies close a silent connection
            })
            .AddJsonProtocol(json => json.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            .AddStackExchangeRedis(options =>
            {
                options.Configuration = valkey.Options("dishpatch-api-live");
                options.Configuration.ChannelPrefix = RedisChannel.Literal("dishpatch-live");
            });
    }

    /// <summary>
    /// WebSockets only. The other transports need every request of a client on the same pod, and the
    /// platform's gateway does not promise that. A browser without WebSockets asks the REST API.
    /// </summary>
    public static void MapLive(this IEndpointRouteBuilder app) => app
        .MapHub<LiveHub>(Path, options =>
        {
            options.Transports = HttpTransportType.WebSockets;
            // Else a connection would outlive its token by hours. The client comes back with a new one.
            options.CloseOnAuthenticationExpiration = true;
        })
        // A connection lasts for minutes or hours: that is not the latency of a request.
        .DisableHttpMetrics();
}
