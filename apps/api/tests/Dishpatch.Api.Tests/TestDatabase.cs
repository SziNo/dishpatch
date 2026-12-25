using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Dishpatch.Api.Tests;

/// <summary>
/// PostgreSQL in a container, set up like the platform's: db/setup.sql is run by an administrator
/// that has CREATEROLE and owns the database, and is not a superuser.
/// </summary>
public sealed partial class TestDatabase : IAsyncDisposable
{
    public const string Admin = "dishpatch_admin";

    private static readonly string s_apps = FindApps();

    private readonly PostgreSqlContainer _container;

    private TestDatabase(PostgreSqlContainer container) => _container = container;

    public string Host => _container.Hostname;

    public int Port => _container.GetMappedPublicPort(5432);

    /// <summary>The container, with the administrator and an empty database.</summary>
    public static async Task<TestDatabase> Start(CancellationToken cancel)
    {
        var image = PostgresImage().Match(await File.ReadAllTextAsync(Path.Combine(s_apps, "compose.yaml"), cancel)).Groups[1].Value;
        var container = new PostgreSqlBuilder(image)
            .WithResourceMapping(FilePath.Of(Path.Combine(s_apps, "db/local-admin.sql")), DirectoryPath.Of("/docker-entrypoint-initdb.d/"))
            .WithResourceMapping(FilePath.Of(Path.Combine(s_apps, "db/setup.sql")), DirectoryPath.Of("/sql/"))
            .Build();
        await container.StartAsync(cancel);
        return new TestDatabase(container);
    }

    /// <summary>The password a role gets in a generation: another generation is a password change.</summary>
    public static string Password(string role, string generation = "first") => $"{role}-{generation}-'quoted\"";

    /// <summary>Runs db/setup.sql with psql, the way the platform does.</summary>
    public Task<ExecResult> RunSetup(CancellationToken cancel, string generation = "first", string user = Admin, string? leaveOut = null)
    {
        string[] variables =
        [
            "DISHPATCH_DB_OWNER_PASSWORD=" + Password("dishpatch_owner", generation),
            "DISHPATCH_DB_API_PASSWORD=" + Password("dishpatch_api", generation),
            "DISHPATCH_DB_KITCHEN_PASSWORD=" + Password("dishpatch_kitchen", generation),
            "DISHPATCH_DB_DISPATCH_PASSWORD=" + Password("dishpatch_dispatch", generation),
        ];
        return _container.ExecAsync(
            ["env", .. variables.Where(v => leaveOut is null || !v.StartsWith(leaveOut, StringComparison.Ordinal)),
                "psql", "--quiet", "-U", user, "-d", "dishpatch", "-f", "/sql/setup.sql"],
            cancel);
    }

    /// <summary>A connection from outside the container, so the password is really checked.</summary>
    public async Task<NpgsqlConnection> Connect(string role, CancellationToken cancel, string? password = null)
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder
        {
            Host = Host,
            Port = Port,
            Database = "dishpatch",
            Username = role,
            Password = password ?? Password(role),
            Pooling = false,
        }.ConnectionString);
        try
        {
            await connection.OpenAsync(cancel);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>The first column of every row, as text.</summary>
    public async Task<List<string>> Query(string role, string sql, CancellationToken cancel, string? password = null)
    {
        await using var connection = await Connect(role, cancel, password);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancel);
        var rows = new List<string>();
        while (await reader.ReadAsync(cancel))
        {
            rows.Add(Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
        }

        return rows;
    }

    /// <summary>The settings of a process that uses this database.</summary>
    public Dictionary<string, string> Settings(string passwordVariable, string role) => new()
    {
        ["DISHPATCH_DB_HOST"] = Host,
        ["DISHPATCH_DB_PORT"] = $"{Port}",
        ["DISHPATCH_DB_NAME"] = "dishpatch",
        ["DISHPATCH_DB_TLS"] = "Disable",
        [passwordVariable] = Password(role),
    };

    public Task Pause(CancellationToken cancel) => _container.PauseAsync(cancel);

    public Task Unpause(CancellationToken cancel) => _container.UnpauseAsync(cancel);

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    private static string FindApps()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "compose.yaml")))
        {
            folder = folder.Parent ?? throw new InvalidOperationException("compose.yaml was not found above the tests");
        }

        return folder.FullName;
    }

    [GeneratedRegex(@"image: (postgres:\S+@sha256:[0-9a-f]{64})")]
    private static partial Regex PostgresImage();
}
