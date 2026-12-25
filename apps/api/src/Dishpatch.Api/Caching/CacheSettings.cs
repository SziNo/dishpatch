using Dishpatch.Shared.Settings;
using StackExchange.Redis;

namespace Dishpatch.Api.Caching;

/// <summary>Where Valkey is. On AWS it takes only TLS connections with a password (the auth token).</summary>
internal sealed record CacheSettings(string Host, int Port, CacheSettings.Tls Mode, string? Password, TimeSpan MenuLifetime)
{
    public enum Tls
    {
        Disable,
        VerifyFull,
    }

    public static CacheSettings Read(SettingsReader reader) => new(
        reader.Required("DISHPATCH_CACHE_HOST"),
        reader.WholeNumber("DISHPATCH_CACHE_PORT", 6379, 1, 65535),
        reader.Choice("DISHPATCH_CACHE_TLS", Tls.VerifyFull),
        reader.Optional("DISHPATCH_CACHE_PASSWORD"),
        TimeSpan.FromSeconds(reader.WholeNumber("DISHPATCH_CACHE_MENU_SECONDS", 60, 1, 3600)));

    public ConfigurationOptions Options(string clientName) => new()
    {
        EndPoints = { { Host, Port } },
        Ssl = Mode == Tls.VerifyFull,
        SslHost = Mode == Tls.VerifyFull ? Host : null,
        Password = Password,
        ClientName = clientName,
        // The service starts without Valkey, and the client keeps trying in the background.
        AbortOnConnectFail = false,
        ConnectTimeout = 2000,
        // A cache that answers later than this is worse than no cache.
        AsyncTimeout = 500,
        // Without a connection a command fails at once; it does not wait for a new connection.
        BacklogPolicy = BacklogPolicy.FailFast,
    };

    // The generated ToString of a record would print the password.
    public override string ToString() => $"{Host}:{Port}";
}
