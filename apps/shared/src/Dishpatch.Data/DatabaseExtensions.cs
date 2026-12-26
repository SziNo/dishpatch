using Dishpatch.Shared.Management;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Dishpatch.Data;

public static class DatabaseExtensions
{
    /// <summary>The connection pool, the DbContext, and the database in /readyz.</summary>
    public static void AddDishpatchDatabase(
        this IServiceCollection services, DatabaseSettings settings, string applicationName)
    {
        services.AddSingleton(_ =>
        {
            var source = new NpgsqlDataSourceBuilder(settings.ConnectionString(applicationName))
            {
                // The pool's name is a metric label. The default is the connection string, host included.
                Name = applicationName,
            };
            RestaurantQuery.Hide(source);
            return source.Build();
        });
        services.AddDbContext<DishpatchDbContext>((provider, options) =>
            options.UseDishpatchNpgsql(provider.GetRequiredService<NpgsqlDataSource>()));
        services.AddSingleton<DatabaseHealthCheck>(); // one, because it remembers the running query
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>(
            "database", tags: [ManagementPort.ReadyTag], timeout: TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// "SELECT 1" on the service's own pool, so a pool that has run dry means "not ready" too.
    /// It stops waiting after the check's timeout, but does not cancel the query: against a server
    /// that hangs, the driver needs many seconds even to cancel. Meanwhile the next probes wait for
    /// the same query, so the probes never hold more than one connection.
    /// </summary>
    private sealed class DatabaseHealthCheck(NpgsqlDataSource source) : IHealthCheck
    {
        private readonly Lock _lock = new();
        private Task _running = Task.CompletedTask;

        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            Task running;
            lock (_lock)
            {
                if (_running.IsCompleted)
                {
                    _running = Ping();
                }

                running = _running;
            }

            await running.WaitAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }

        private async Task Ping()
        {
            await using var command = source.CreateCommand("SELECT 1");
            command.CommandTimeout = 5;
            await command.ExecuteScalarAsync();
        }
    }
}
