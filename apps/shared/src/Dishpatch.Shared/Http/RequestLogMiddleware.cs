using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Shared.Http;

/// <summary>One line per request. The field names are a contract: dashboards and the triage read them.</summary>
internal sealed partial class RequestLogMiddleware(RequestDelegate next, ILoggerFactory loggerFactory)
{
    public const string LoggerName = "Dishpatch.RequestLog";

    private readonly ILogger _logger = loggerFactory.CreateLogger(LoggerName);

    public async Task InvokeAsync(HttpContext context)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            var status = context.Response.StatusCode;
            var level = status >= 500 ? LogLevel.Error : LogLevel.Information;
            var method = RequestInfo.Method(context);
            var route = RequestInfo.Route(context);
            var durationMs = Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 1);
            var address = context.Connection.RemoteIpAddress;
            var ip = (address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address)?.ToString();
            var userId = context.User.FindFirst("sub")?.Value;
            LogRequest(_logger, level, method, route, status, durationMs, ip, context.TraceIdentifier, userId);
        }
    }

    [LoggerMessage(Message = "{Method} {Path} {Status} in {DurationMs} ms")]
    private static partial void LogRequest(
        ILogger logger,
        LogLevel level,
        string method,
        string path,
        int status,
        double durationMs,
        string? ip,
        string requestId,
        string? userId);
}
