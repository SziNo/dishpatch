using Dishpatch.Shared.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Dishpatch.Shared.Management;

/// <summary>/healthz, /readyz and /metrics, on the management port only.</summary>
public static class ManagementPort
{
    /// <summary>The tag of a health check that /readyz runs.</summary>
    public const string ReadyTag = "ready";

    /// <summary>
    /// The port the connection came in on. Not the Host header (RequireHost): a client can write
    /// any port there.
    /// </summary>
    internal static bool IsManagement(HttpContext context, ServiceSettings settings) =>
        context.Connection.LocalPort == settings.ManagementPort;

    internal static void UseManagementPort(this IApplicationBuilder app, ServiceSettings settings) =>
        app.MapWhen(context => IsManagement(context, settings), management =>
        {
            // Probes and scrapes must not count in the API's request metrics: they are quick and
            // frequent, and would make the p95 look better than it is.
            management.Use((context, next) =>
            {
                if (context.Features.Get<IHttpMetricsTagsFeature>() is { } metrics)
                {
                    metrics.MetricsDisabled = true;
                }

                return next(context);
            });

            // Alive: the process answers. It runs no check, so an outage of a dependency cannot
            // restart every pod at once.
            management.UseHealthChecks("/healthz", new HealthCheckOptions
            {
                Predicate = _ => false,
                ResponseWriter = WriteHealth,
            });
            management.UseHealthChecks("/readyz", new HealthCheckOptions
            {
                Predicate = check => check.Tags.Contains(ReadyTag),
                ResponseWriter = WriteHealth,
            });
            management.UseOpenTelemetryPrometheusScrapingEndpoint("/metrics");
            management.Run(context =>
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            });
        });

    /// <summary>The names and results only: an exception's text could hold a host name or a user.</summary>
    private static Task WriteHealth(HttpContext context, HealthReport report) =>
        context.Response.WriteAsJsonAsync(new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(entry => entry.Key, entry => entry.Value.Status.ToString()),
        });
}
