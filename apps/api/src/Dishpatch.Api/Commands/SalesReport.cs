using System.Diagnostics;
using System.Runtime.InteropServices;
using Dishpatch.Data;
using Dishpatch.Shared;
using Dishpatch.Shared.Logging;
using Dishpatch.Shared.Settings;
using Npgsql;
using NpgsqlTypes;

namespace Dishpatch.Api.Commands;

/// <summary>
/// A batch job for the accounting: for each dish and each day, how much was sold in the 7, 30 and 90 days before it, and
/// what was bought together with it. It only reads. It uses the database of the shop, so it belongs into the night.
/// </summary>
internal static partial class SalesReport
{
    public const string Command = "sales-report";

    /// <summary>A name of its own in the logs and in pg_stat_activity: it is not the API, it only shares its image.</summary>
    private const string ServiceName = "dishpatch-sales-report";

    private const string Query = """
        WITH sold AS (
          SELECT line.order_id, line.quantity, line.quantity * line.unit_price_cents AS cents
          FROM dishpatch.order_lines line JOIN dishpatch.orders placed ON placed.id = line.order_id
          WHERE line.dish_id = $1 AND placed.status = 'delivered' AND placed.created_at >= $2 AND placed.created_at < $3)
        SELECT (SELECT coalesce(sum(quantity), 0) FROM sold)::bigint,
               (SELECT coalesce(sum(cents), 0) FROM sold)::bigint,
               (SELECT other.dish_id FROM dishpatch.order_lines other JOIN sold USING (order_id)
                WHERE other.dish_id <> $1 GROUP BY other.dish_id ORDER BY count(*) DESC, other.dish_id LIMIT 1)
        """;

    private static readonly int[] s_windows = [7, 30, 90];

    /// <returns>The exit code: 0 done, 1 failed or stopped.</returns>
    public static async Task<int> Run()
    {
        using var loggers = LoggerFactory.Create(logging => logging.AddJsonLines(ServiceName));
        var logger = loggers.CreateLogger("Dishpatch.Report");

        var reader = new SettingsReader(new ConfigurationBuilder().AddEnvironmentVariables().Build());
        var database = DatabaseSettings.Read(reader, DatabaseRoles.Api, "DISHPATCH_DB_PASSWORD");
        var days = reader.WholeNumber("DISHPATCH_REPORT_DAYS", 30, 1, 366);
        var readers = reader.WholeNumber("DISHPATCH_REPORT_READERS", 2, 1, 50);
        reader.ThrowIfInvalid();

        using var stop = new CancellationTokenSource();
        using var onTerm = PosixSignalRegistration.Create(
            PosixSignal.SIGTERM, signal =>
            {
                signal.Cancel = true;
                stop.Cancel();
            });

        var connection = new NpgsqlConnectionStringBuilder((database with { MaxPoolSize = readers }).ConnectionString(ServiceName))
        {
            Options = "-c default_transaction_read_only=on", // the role could write, the report must not
        };
        try
        {
            await using var source = NpgsqlDataSource.Create(connection);
            await Write(source, days, readers, logger, stop.Token);
            return 0;
        }
#pragma warning disable CA1031 // The last stop: whatever went wrong becomes a JSON line and an exit code.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            if (stop.IsCancellationRequested)
            {
                Stopped(logger);
            }
            else
            {
                Failed(logger, exception);
            }

            return 1;
        }
    }

    private static async Task Write(NpgsqlDataSource source, int days, int readers, ILogger logger, CancellationToken cancel)
    {
        var start = Stopwatch.GetTimestamp();
        var dishes = new List<Guid>();
        await using (var command = source.CreateCommand("SELECT id FROM dishpatch.dishes ORDER BY id"))
        await using (var rows = await command.ExecuteReaderAsync(cancel))
        {
            while (await rows.ReadAsync(cancel))
            {
                dishes.Add(rows.GetGuid(0));
            }
        }

        var today = DateTime.UtcNow.Date;
        var parts =
            from back in Enumerable.Range(0, days)
            from dish in dishes
            from window in s_windows
            select (Dish: dish, Until: today.AddDays(1 - back), Window: window);
        var all = days * dishes.Count * s_windows.Length;
        Started(logger, ServiceVersion.Current.Version, dishes.Count, days, readers, all);

        var done = 0;
        await Parallel.ForEachAsync(
            parts, new ParallelOptions { MaxDegreeOfParallelism = readers, CancellationToken = cancel }, async (part, cancelPart) =>
            {
                var (sold, cents, together) = await Read(source, part.Dish, part.Until, part.Window, cancelPart);
                if (part.Until > today && part.Window == 30)
                {
                    Sold(logger, part.Dish, sold, cents, together);
                }

                var now = Interlocked.Increment(ref done);
                if (now % Math.Max(all / 20, 1) == 0)
                {
                    Progress(logger, now, all, (long)Stopwatch.GetElapsedTime(start).TotalSeconds);
                }
            });
        Finished(logger, all, (long)Stopwatch.GetElapsedTime(start).TotalSeconds);
    }

    private static async Task<(long Sold, long Cents, Guid? Together)> Read(
        NpgsqlDataSource source, Guid dish, DateTime until, int window, CancellationToken cancel)
    {
        await using var command = source.CreateCommand(Query);
        command.Parameters.Add(new() { Value = dish });
        command.Parameters.Add(new() { Value = until.AddDays(-window), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        command.Parameters.Add(new() { Value = until, NpgsqlDbType = NpgsqlDbType.TimestampTz });
        await using var row = await command.ExecuteReaderAsync(cancel);
        await row.ReadAsync(cancel);
        return (row.GetInt64(0), row.GetInt64(1), await row.IsDBNullAsync(2, cancel) ? null : row.GetGuid(2));
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Sales report started: version {Version}, {Dishes} dishes, {Days} days, {Readers} readers, {Queries} queries")]
    private static partial void Started(ILogger logger, string version, int dishes, int days, int readers, int queries);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Dish {DishId} in the last 30 days: {Sold} sold for {Cents} cents, most often together with {TogetherWith}")]
    private static partial void Sold(ILogger logger, Guid dishId, long sold, long cents, Guid? togetherWith);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sales report: {Done} of {Queries} queries after {Seconds} seconds")]
    private static partial void Progress(ILogger logger, int done, int queries, long seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sales report finished: {Queries} queries in {Seconds} seconds")]
    private static partial void Finished(ILogger logger, int queries, long seconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sales report stopped before its end")]
    private static partial void Stopped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The sales report failed")]
    private static partial void Failed(ILogger logger, Exception exception);
}
