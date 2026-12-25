using Microsoft.AspNetCore.Http;

namespace Dishpatch.Shared.Http;

/// <summary>
/// Keeps the gateway's X-Request-Id (Envoy sends a UUID) or makes a new one. Anything that is not
/// a UUID is replaced: the id goes into the logs, and the header is free text for a client.
/// </summary>
internal sealed class RequestIdMiddleware(RequestDelegate next)
{
    public const string Header = "X-Request-Id";

    public Task InvokeAsync(HttpContext context)
    {
        var id = Guid.TryParseExact(context.Request.Headers[Header], "D", out var given) ? given : Guid.NewGuid();
        context.TraceIdentifier = id.ToString("D");
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[Header] = context.TraceIdentifier;
            return Task.CompletedTask;
        });
        return next(context);
    }
}
