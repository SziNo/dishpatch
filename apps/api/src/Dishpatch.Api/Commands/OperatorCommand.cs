using System.Runtime.InteropServices;
using Dishpatch.Api.Demo;
using Dishpatch.Data;
using Dishpatch.Shared.Logging;
using Dishpatch.Shared.Settings;
using Microsoft.EntityFrameworkCore;

namespace Dishpatch.Api.Commands;

/// <summary>
/// The commands an operator or a deploy runs with the api's image. They sign in as the owner role,
/// whose password the running services never get.
/// </summary>
internal static partial class OperatorCommand
{
    /// <summary>Any number, as long as every version of the commands uses the same.</summary>
    private const long CommandLock = 4_716_020_263;

    /// <returns>The exit code: 0 done, 1 failed, 2 no such command.</returns>
    public static async Task<int> Run(string serviceName, string command)
    {
        using var loggers = LoggerFactory.Create(logging => logging.AddJsonLines(serviceName));
        var logger = loggers.CreateLogger("Dishpatch.Command");

        Func<DishpatchDbContext, ILogger, CancellationToken, Task>? action = command switch
        {
            "migrate" => Migrate,
            "seed-demo" => SeedDemo,
            _ => null,
        };
        if (action is null)
        {
            UnknownCommand(logger);
            return 2;
        }

        var reader = new SettingsReader(new ConfigurationBuilder().AddEnvironmentVariables().Build());
        var settings = DatabaseSettings.Read(reader, DatabaseRoles.Owner, "DISHPATCH_DB_OWNER_PASSWORD");
        reader.ThrowIfInvalid();

        using var stop = new CancellationTokenSource();
        using var onTerm = PosixSignalRegistration.Create(
            PosixSignal.SIGTERM, signal =>
            {
                signal.Cancel = true; // end through the transaction's rollback, not in the middle
                stop.Cancel();
            });

        var options = new DbContextOptionsBuilder<DishpatchDbContext>();
        options.UseDishpatchNpgsql(settings.ConnectionString($"{serviceName}-{command}"));
        await using var context = new DishpatchDbContext(options.Options);
        try
        {
            await OneAtATime(context, stop.Token);
            await action(context, logger, stop.Token);
            return 0;
        }
#pragma warning disable CA1031 // The last stop: whatever went wrong becomes a JSON line and an exit code.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            CommandFailed(logger, exception, command);
            return 1;
        }
    }

    /// <summary>
    /// Waits until no other command runs on this database. EF Core has a lock of its own, but on an
    /// empty database two migrates at once still collided (MigrationTests). The lock belongs to the
    /// connection, so it is gone when the process ends, however it ends.
    /// </summary>
    private static async Task OneAtATime(DishpatchDbContext context, CancellationToken cancel)
    {
        await context.Database.OpenConnectionAsync(cancel); // EF Core keeps an opened connection
        context.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_lock({CommandLock})", cancel);
    }

    private static async Task Migrate(DishpatchDbContext context, ILogger logger, CancellationToken cancel)
    {
        var before = (await context.Database.GetAppliedMigrationsAsync(cancel)).Count();
        await context.Database.MigrateAsync(cancel);
        var after = (await context.Database.GetAppliedMigrationsAsync(cancel)).ToList();
        var current = after[^1];
        MigrationsApplied(logger, after.Count - before, current);
    }

    private static async Task SeedDemo(DishpatchDbContext context, ILogger logger, CancellationToken cancel)
    {
        var data = DemoData.Create();
        var added = await DemoSeeder.Seed(context, data, cancel);
        if (added)
        {
            DemoDataWritten(logger, data.Restaurants.Count, data.Users.Count, data.Couriers.Count);
        }
        else
        {
            DemoDataPresent(logger);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Migrations applied: {Applied}, the database is at {Current}")]
    private static partial void MigrationsApplied(ILogger logger, int applied, string current);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Demo data written: {Restaurants} restaurants, {Users} users, {Couriers} couriers")]
    private static partial void DemoDataWritten(ILogger logger, int restaurants, int users, int couriers);

    [LoggerMessage(Level = LogLevel.Information, Message = "The demo data is already there, nothing was changed")]
    private static partial void DemoDataPresent(ILogger logger);

    [LoggerMessage(Level = LogLevel.Critical, Message = "No such command. Use migrate, seed-demo or sales-report, or none for the API")]
    private static partial void UnknownCommand(ILogger logger);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The command {Command} failed")]
    private static partial void CommandFailed(ILogger logger, Exception exception, string command);
}
