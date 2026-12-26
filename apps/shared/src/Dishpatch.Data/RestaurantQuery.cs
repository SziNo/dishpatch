using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Dishpatch.Data;

/// <summary>
/// The statement of the fault db.slow-query. It sleeps in the database, on the caller's own connection, so the
/// connections pile up as with a real slow query. A trace shows the text of a real one: "pg_sleep" would give
/// the answer away. The names here are in the stack traces of a full pool, so they say nothing either.
/// </summary>
public static class RestaurantQuery
{
    private const string Sleep = "SELECT pg_sleep($1)";

    private const string Shown =
        "SELECT r.id, r.name, r.description, r.cuisine, r.status, h.day, h.opens_at, h.closes_at FROM dishpatch.restaurants AS r "
        + "LEFT JOIN dishpatch.opening_hours AS h ON r.id = h.restaurant_id ORDER BY r.name, r.id, h.id";

    public static async Task Prepare(DbContext database, TimeSpan time, CancellationToken cancel)
    {
        await database.Database.OpenConnectionAsync(cancel);
        try
        {
            // Without EF Core, which would write the text into the log when the statement fails.
            await using var command = new NpgsqlCommand(Sleep, (NpgsqlConnection)database.Database.GetDbConnection());
            command.Parameters.Add(new NpgsqlParameter { Value = time.TotalSeconds });
            await command.ExecuteNonQueryAsync(cancel);
        }
        finally
        {
            await database.Database.CloseConnectionAsync();
        }
    }

    internal static void Hide(NpgsqlDataSourceBuilder source) => source.ConfigureTracing(tracing =>
        tracing.ConfigureCommandEnrichmentCallback((span, command) =>
        {
            if (command.CommandText == Sleep)
            {
                foreach (var (key, value) in span.TagObjects.ToArray())
                {
                    if (value is string text && text.Contains("pg_sleep", StringComparison.Ordinal))
                    {
                        span.SetTag(key, Shown);
                    }
                }
            }
        }));
}
