using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Testing;

/// <summary>A payment provider that behaves as badly as a test asks, and remembers its calls.</summary>
public sealed class FakePayments : IAsyncDisposable
{
    private readonly WebApplication _app;

    private FakePayments(WebApplication app) => _app = app;

    public ConcurrentQueue<(string Key, string TraceParent)> Calls { get; } = new();

    /// <summary>Gets the number of the call, from 1, and writes the answer.</summary>
    public Func<int, HttpContext, Task> Behaviour { get; set; } = (_, context) => Approve(context);

    /// <summary>The captures and the refunds.</summary>
    public ConcurrentQueue<(string Action, string TraceParent)> Settlements { get; } = new();

    /// <summary>Gets the number of the call, from 1.</summary>
    public Func<int, IResult> SettlementStatus { get; set; } = _ => Results.Ok();

    public string Url => _app.Urls.Single();

    public static async Task<FakePayments> Start(CancellationToken cancel)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var payments = new FakePayments(builder.Build());
        payments._app.MapPost("/v1/authorizations", context =>
        {
            payments.Calls.Enqueue((context.Request.Headers["Idempotency-Key"].ToString(), context.Request.Headers.TraceParent.ToString()));
            return payments.Behaviour(payments.Calls.Count, context);
        });
        payments._app.MapPost("/v1/authorizations/{id}/{action}", (string id, string action, HttpContext context) =>
        {
            payments.Settlements.Enqueue((action, context.Request.Headers.TraceParent.ToString()));
            return payments.SettlementStatus(payments.Settlements.Count);
        });
        await payments._app.StartAsync(cancel);
        return payments;
    }

    public static Task Approve(HttpContext context)
    {
        context.Response.StatusCode = 201;
        return context.Response.WriteAsJsonAsync(new { id = "pay_test", status = "authorized" });
    }

    public static Task Fail(HttpContext context)
    {
        context.Response.StatusCode = 500;
        return Task.CompletedTask;
    }

    public static Task Fail(HttpContext context, string body)
    {
        context.Response.StatusCode = 500;
        return context.Response.WriteAsync(body);
    }

    public static async Task Hang(HttpContext context)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), context.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            // The caller has given up.
        }
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
