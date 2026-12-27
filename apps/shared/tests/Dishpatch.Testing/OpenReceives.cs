using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Dishpatch.Testing;

/// <summary>
/// Stands between a service and the real SQS emulator, and forces one order of events: every receive stays open until it brings
/// a message, or until four seconds after the stop of the service. So the second receiver of a stopping service is always still
/// asking when the first one gives its message back. By itself that is a matter of luck.
/// </summary>
public sealed class OpenReceives : IAsyncDisposable
{
    private static readonly TimeSpan s_afterTheStop = TimeSpan.FromSeconds(4); // a real one lasts for five seconds at most

    private readonly WebApplication _app;
    private readonly HttpClient _emulator = new();
    private long _end = long.MaxValue;
    private int _open;
    private int _handedOut;

    private OpenReceives(WebApplication app) => _app = app;

    /// <summary>The address of the queue through here.</summary>
    public string Url { get; private set; } = "";

    /// <summary>Receives that wait for a message now.</summary>
    public int Open => Volatile.Read(ref _open);

    /// <summary>How often a message was given to the service: each time counts as one of its five tries.</summary>
    public int HandedOut => Volatile.Read(ref _handedOut);

    /// <param name="queueUrl">The queue of the emulator.</param>
    /// <param name="cancel">Stops the start.</param>
    public static async Task<OpenReceives> Start(string queueUrl, CancellationToken cancel)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var target = new Uri(queueUrl);
        var between = new OpenReceives(builder.Build());
        between._app.Run(context => between.Forward(context, target)); // before the start: later it would be ignored
        await between._app.StartAsync(cancel);
        between.Url = between._app.Urls.Single() + target.AbsolutePath;
        return between;
    }

    /// <summary>Call it right before the service gets its SIGTERM.</summary>
    public void Stopping() => Volatile.Write(ref _end, DateTime.UtcNow.Add(s_afterTheStop).Ticks);

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        _emulator.Dispose();
    }

    private async Task Forward(HttpContext context, Uri emulator)
    {
        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync(context.RequestAborted);
        var action = context.Request.Headers["X-Amz-Target"].ToString();
        var (status, type, answer) = action.EndsWith(".ReceiveMessage", StringComparison.Ordinal)
            ? await Receive(context, emulator, body)
            : await Send(context, emulator, body);
        context.Response.StatusCode = status;
        context.Response.ContentType = type;
        await context.Response.WriteAsync(answer);
    }

    private async Task<(int, string?, string)> Receive(HttpContext context, Uri emulator, string body)
    {
        var request = JsonNode.Parse(body)!;
        request["WaitTimeSeconds"] = 1;
        Interlocked.Increment(ref _open);
        try
        {
            while (true)
            {
                var answer = await Send(context, emulator, request.ToJsonString());
                using var content = JsonDocument.Parse(answer.Item3);
                if (content.RootElement.TryGetProperty("Messages", out var messages) && messages.ValueKind == JsonValueKind.Array && messages.GetArrayLength() > 0)
                {
                    Interlocked.Add(ref _handedOut, messages.GetArrayLength());
                    return answer;
                }

                if (answer.Item1 != 200 || DateTime.UtcNow.Ticks >= Volatile.Read(ref _end))
                {
                    return answer;
                }
            }
        }
        finally
        {
            Interlocked.Decrement(ref _open);
        }
    }

    private async Task<(int, string?, string)> Send(HttpContext context, Uri emulator, string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(emulator, context.Request.Path)) { Content = new StringContent(body) };
        request.Content.Headers.Remove("Content-Type");
        foreach (var name in new[] { "Content-Type", "X-Amz-Target", "X-Amz-Date", "Authorization" })
        {
            if (context.Request.Headers.TryGetValue(name, out var value) && !request.Headers.TryAddWithoutValidation(name, value.ToString()))
            {
                request.Content.Headers.TryAddWithoutValidation(name, value.ToString());
            }
        }

        // Not with RequestAborted: what the emulator has given out must be counted.
        using var response = await _emulator.SendAsync(request);
        return ((int)response.StatusCode, response.Content.Headers.ContentType?.ToString(), await response.Content.ReadAsStringAsync());
    }
}
