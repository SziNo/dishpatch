using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Dishpatch.Shared.Faults;
using Dishpatch.Shared.Http;
using Dishpatch.Shared.Logging;
using Dishpatch.Shared.Management;
using Dishpatch.Shared.Settings;
using Dishpatch.Shared.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Shared;

/// <summary>What every HTTP service of Dishpatch shares: the platform contract, in two calls.</summary>
public static class DishpatchDefaults
{
    /// <summary>Reads and checks the settings, and sets up logs, telemetry, ports and errors.</summary>
    /// <param name="isWorker">A worker has the management port only.</param>
    /// <exception cref="SettingsException">A setting is wrong.</exception>
    public static ServiceSettings AddDishpatchDefaults(this WebApplicationBuilder builder, string serviceName, bool isWorker = false)
    {
        // Settings come from the environment only: no appsettings.json that could hide a value.
        foreach (var file in builder.Configuration.Sources.OfType<JsonConfigurationSource>().ToArray())
        {
            builder.Configuration.Sources.Remove(file);
        }

        var settings = ServiceSettings.Read(serviceName, builder.Configuration);
        var services = builder.Services;
        services.AddSingleton(settings);

        var reader = new SettingsReader(builder.Configuration);
        services.AddSingleton(FaultSettings.Read(reader, serviceName));
        reader.ThrowIfInvalid();
        services.AddHostedService<ChangeEvent>();
        services.AddSingleton<FaultSwitch>();
        services.AddHostedService(provider => provider.GetRequiredService<FaultSwitch>());
        services.AddHostedService<MemoryLeak>();

        // The framework's own chatter stays at warnings: the request log says it better.
        var frameworkLevel = settings.LogLevel > LogLevel.Warning ? settings.LogLevel : LogLevel.Warning;
        builder.Logging.ClearProviders()
            .AddJsonLines(serviceName)
            .SetMinimumLevel(settings.LogLevel)
            .AddFilter("Microsoft.AspNetCore", frameworkLevel)
            .AddFilter("Microsoft.EntityFrameworkCore", frameworkLevel)
            .AddFilter("Npgsql", frameworkLevel)
            .AddFilter("Amazon", frameworkLevel)
            .AddFilter("AWSSDK", frameworkLevel)
            .AddFilter("Polly", frameworkLevel) // a failed try is a warning; the good ones are not worth a line
            .AddFilter("System.Net.Http", frameworkLevel);

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            if (!isWorker)
            {
                kestrel.ListenAnyIP(settings.HttpPort);
            }

            kestrel.ListenAnyIP(settings.ManagementPort);
        });

        // On SIGTERM: stop accepting connections, then finish the running requests for this long.
        services.Configure<HostOptions>(host =>
            host.ShutdownTimeout = TimeSpan.FromSeconds(settings.ShutdownTimeoutSeconds));

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor;
            // From right to left, until the first address that is not a trusted proxy.
            options.ForwardLimit = null;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
            foreach (var network in settings.TrustedProxies)
            {
                options.KnownIPNetworks.Add(network);
            }
        });

        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            context.ProblemDetails.Extensions["requestId"] = context.HttpContext.TraceIdentifier;
            // The same form as trace_id in the logs, not the whole traceparent.
            context.ProblemDetails.Extensions["traceId"] = Activity.Current?.TraceId.ToHexString();
            if (context.ProblemDetails is HttpValidationProblemDetails invalid)
            {
                // The fields' names as the client wrote them: "openingHours", not "OpeningHours".
                invalid.Errors = invalid.Errors.ToDictionary(
                    error => string.Join('.', error.Key.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)),
                    error => error.Value);
            }
        });
        services.Configure<ExceptionHandlerOptions>(options => options.StatusCodeSelector = exception => exception switch
        {
            BadHttpRequestException bad => bad.StatusCode,
            DependencyUnavailableException => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError,
        });
        // The same answer to a bad request in every environment.
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);

        services.AddHealthChecks();
        services.AddTelemetry(settings, ServiceVersion.Current.Version);
        return settings;
    }

    /// <summary>The middleware, in an order that matters. Map the endpoints after it.</summary>
    public static void UseDishpatchDefaults(this WebApplication app)
    {
        var settings = app.Services.GetRequiredService<ServiceSettings>();

        // First: the management port leaves the pipeline here, without a request log.
        app.UseManagementPort(settings);
        app.UseForwardedHeaders();
        app.UseMiddleware<RequestIdMiddleware>();
        // Outside the exception handler, so it sees the final status.
        app.UseMiddleware<RequestLogMiddleware>();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        // Before routing. The explicit UseRouting matters: without it WebApplication would route first.
        app.UseMiddleware<HeadMiddleware>();
        app.UseRouting();
    }
}

/// <summary>The version of the running service, from the build ("0.1.0+commit").</summary>
public sealed record ServiceVersion(string Version, string Commit)
{
    public static ServiceVersion Current { get; } = Read();

    private static ServiceVersion Read()
    {
        var parts = Assembly.GetEntryAssembly()
            ?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+', 2) ?? [];
        var commit = parts.Length > 1 ? parts[1] : "unknown";
        return new ServiceVersion(parts.Length > 0 ? parts[0] : "unknown", commit.Length > 7 ? commit[..7] : commit);
    }
}
