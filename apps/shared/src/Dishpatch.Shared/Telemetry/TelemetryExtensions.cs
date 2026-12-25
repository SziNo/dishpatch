using System.Diagnostics;
using Dishpatch.Shared.Http;
using Dishpatch.Shared.Management;
using Dishpatch.Shared.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Dishpatch.Shared.Telemetry;

internal static class TelemetryExtensions
{
    /// <summary>
    /// The attributes a server span may keep. The instrumentation also records what the client
    /// typed (the path, the query, the user agent, the host), and an AI reads the traces later.
    /// </summary>
    private static readonly HashSet<string> s_allowedServerTags =
    [
        "http.request.method", "http.response.status_code", "http.route",
        "network.protocol.version", "url.scheme", "error.type",
    ];

    public static void AddTelemetry(this IServiceCollection services, ServiceSettings settings, string version)
    {
        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(settings.ServiceName, serviceVersion: version))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter("System.Runtime")
                // The connection pool and the commands. A string, not the Npgsql.OpenTelemetry package,
                // which holds nothing else, so a service without a database needs no driver.
                .AddMeter("Npgsql")
                // Every meter of our own: "Dishpatch.Orders" and the like.
                .AddMeter("Dishpatch.*")
                .AddPrometheusExporter());

        if (settings.OtlpEndpoint is null)
        {
            return; // Without an endpoint there is no tracing. ASP.NET Core still makes the ids for the logs.
        }

        telemetry.WithTracing(tracing => tracing
            .AddSource("Dishpatch.*")
            .AddSource("Npgsql")
            .AddAspNetCoreInstrumentation(options =>
            {
                options.Filter = context => !ManagementPort.IsManagement(context, settings) && !IsWebSocket(context);
                options.EnrichWithHttpResponse = (activity, response) => RemoveClientText(activity, response.HttpContext);
            })
            // Only calls made for something: the workers ask SQS for messages all day long, and each
            // of those calls would be a trace of its own.
            .AddHttpClientInstrumentation(options =>
                options.FilterHttpRequestMessage = _ => Activity.Current?.ParentId is not null)
            // It reads OTEL_EXPORTER_OTLP_ENDPOINT, _PROTOCOL and _HEADERS itself.
            .AddOtlpExporter());
    }

    /// <summary>It lasts for hours, so its span would come hours late and say nothing.</summary>
    private static bool IsWebSocket(HttpContext context) =>
        context.Features.Get<IHttpUpgradeFeature>()?.IsUpgradableRequest == true
        || context.Features.Get<IHttpExtendedConnectFeature>()?.IsExtendedConnect == true;

    private static void RemoveClientText(Activity activity, HttpContext context)
    {
        foreach (var (key, _) in activity.TagObjects.ToArray())
        {
            if (!s_allowedServerTags.Contains(key))
            {
                activity.SetTag(key, null); // null removes the tag
            }
        }

        activity.SetTag("url.path", RequestInfo.Route(context));
    }
}
