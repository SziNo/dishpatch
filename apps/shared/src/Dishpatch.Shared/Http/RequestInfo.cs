using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Dishpatch.Shared.Http;

/// <summary>What may be said about a request in logs and traces: nothing a client typed.</summary>
internal static class RequestInfo
{
    public const string Unmatched = "(unmatched)";
    public const string OtherMethod = "_OTHER";

    /// <summary>
    /// The route template. The exception handler clears the request's endpoint, but keeps the
    /// original one in its feature, so a failed request still has its template.
    /// </summary>
    public static string Route(HttpContext context)
    {
        var endpoint = context.Features.Get<IExceptionHandlerFeature>()?.Endpoint ?? context.GetEndpoint();
        return (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? Unmatched;
    }

    /// <summary>HTTP allows any word as a method, so an unknown one is free text too.</summary>
    public static string Method(HttpContext context)
    {
        var method = HttpMethods.GetCanonicalizedValue(context.Request.Method);
        return method is "GET" or "HEAD" or "POST" or "PUT" or "PATCH" or "DELETE" or "OPTIONS" or "TRACE" or "CONNECT"
            ? method
            : OtherMethod;
    }
}
