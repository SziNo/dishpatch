using Microsoft.AspNetCore.Http;

namespace Dishpatch.Shared.Http;

/// <summary>
/// HEAD answers like GET, without the body. MapGet alone answers 405 to HEAD. Routing sees a GET;
/// Kestrel remembers the real method and drops the body.
/// </summary>
internal sealed class HeadMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!HttpMethods.IsHead(context.Request.Method))
        {
            await next(context);
            return;
        }

        context.Request.Method = HttpMethods.Get;
        try
        {
            await next(context);
        }
        finally
        {
            // The request log and the metrics are written later, with the real method.
            context.Request.Method = HttpMethods.Head;
        }
    }
}
