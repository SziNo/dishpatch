using Dishpatch.Shared.Settings;
using Npgsql;

namespace Dishpatch.Data;

/// <summary>Where the database is, and how to sign in.</summary>
public sealed record DatabaseSettings(
    string Host, int Port, string Name, string User, string Password, DatabaseSettings.Tls Mode, string? RootCertificate, int MaxPoolSize)
{
    /// <summary>The TLS modes worth having: "prefer" would silently fall back to plain text.</summary>
    public enum Tls
    {
        Disable,
        Require,
        VerifyFull,
    }

    /// <param name="reader">The caller checks it for problems, together with its other settings.</param>
    /// <param name="user">One of <see cref="DatabaseRoles"/>.</param>
    /// <param name="passwordVariable">The variable that holds this role's password.</param>
    public static DatabaseSettings Read(SettingsReader reader, string user, string passwordVariable) => new(
        reader.Required("DISHPATCH_DB_HOST"),
        reader.WholeNumber("DISHPATCH_DB_PORT", 5432, 1, 65535),
        reader.Required("DISHPATCH_DB_NAME"),
        user,
        reader.Required(passwordVariable),
        reader.Choice("DISHPATCH_DB_TLS", Tls.VerifyFull),
        reader.OptionalFile("DISHPATCH_DB_TLS_CA_FILE"),
        reader.WholeNumber("DISHPATCH_DB_MAX_POOL_SIZE", 20, 1, 500));

    public string ConnectionString(string applicationName) => new NpgsqlConnectionStringBuilder
    {
        Host = Host,
        Port = Port,
        Database = Name,
        Username = User,
        Password = Password,
        SslMode = Mode switch
        {
            Tls.Disable => SslMode.Disable,
            Tls.Require => SslMode.Require,
            _ => SslMode.VerifyFull,
        },
        RootCertificate = RootCertificate,
        // The chiseled image has no Kerberos library, and no environment uses it.
        GssEncryptionMode = GssEncryptionMode.Disable,
        // Seconds to connect. The default of 15 keeps a request waiting long after its user has left.
        Timeout = 5,
        MaxPoolSize = MaxPoolSize,
        ApplicationName = applicationName,
    }.ConnectionString;

    // The generated ToString of a record would print the password.
    public override string ToString() => $"{User}@{Host}:{Port}/{Name}";
}
