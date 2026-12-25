using System.Runtime.CompilerServices;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Dishpatch.Testing;

/// <summary>
/// The SQS emulator with the queues of the local stack (queues/elasticmq.conf). It starts in a
/// moment, so every test has its own: a program that was killed may still hold a message of the last one.
/// </summary>
public sealed class TestQueues : IAsyncLifetime
{
    private readonly IContainer _container = new ContainerBuilder(Repository.Image("elasticmq-native"))
        .WithResourceMapping(FilePath.Of(Path.Combine(Repository.Apps, "queues/elasticmq.conf")), DirectoryPath.Of("/opt/"))
        .WithPortBinding(9324, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request =>
            request.ForPort(9324).ForPath("/?Action=ListQueues")))
        .Build();

    private AmazonSQSClient? _client;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public AmazonSQSClient Client => _client ?? throw new InvalidOperationException("Not started");

    /// <summary>
    /// The services take their credentials from the SDK's default chain. In a test that must never
    /// find the developer's own, so every process of the tests gets these and no files to read.
    /// </summary>
#pragma warning disable CA2255 // This library is for tests only, and it must run before any of them.
    [ModuleInitializer]
#pragma warning restore CA2255
    public static void NoRealCredentials()
    {
        Environment.SetEnvironmentVariable("AWS_ACCESS_KEY_ID", "test-only");
        Environment.SetEnvironmentVariable("AWS_SECRET_ACCESS_KEY", "test-only");
        Environment.SetEnvironmentVariable("AWS_SESSION_TOKEN", null);
        Environment.SetEnvironmentVariable("AWS_PROFILE", null);
        Environment.SetEnvironmentVariable("AWS_CONFIG_FILE", "/dev/null");
        Environment.SetEnvironmentVariable("AWS_SHARED_CREDENTIALS_FILE", "/dev/null");
        Environment.SetEnvironmentVariable("AWS_EC2_METADATA_DISABLED", "true");
    }

    public string Url(string queue) => $"http://{_container.Hostname}:{_container.GetMappedPublicPort(9324)}/000000000000/dishpatch-{queue}";

    /// <summary>The settings of a service that uses these queues, with quick retries.</summary>
    public Dictionary<string, string> Settings(params string[] queues)
    {
        var settings = new Dictionary<string, string> { ["DISHPATCH_QUEUE_RETRY_SECONDS"] = "0" };
        foreach (var queue in queues)
        {
            settings[$"DISHPATCH_QUEUE_{queue.ToUpperInvariant()}_URL"] = Url(queue);
            settings[$"DISHPATCH_QUEUE_{queue.ToUpperInvariant()}_DLQ_URL"] = Url(queue + "-dlq");
        }

        return settings;
    }

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync(Cancel);
        _client = new AmazonSQSClient(
            new BasicAWSCredentials("test-only", "test-only"),
            new AmazonSQSConfig { ServiceURL = new Uri(Url("kitchen")).GetLeftPart(UriPartial.Authority), AuthenticationRegion = "local" });
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        await _container.DisposeAsync();
    }

    /// <summary>How long a message is hidden after somebody took it. The local stack has 30 seconds.</summary>
    public Task HideFor(string queue, int seconds) => Client.SetQueueAttributesAsync(
        Url(queue), new Dictionary<string, string> { ["VisibilityTimeout"] = $"{seconds}" }, Cancel);

    public Task Pause() => _container.PauseAsync(Cancel);

    public Task Unpause() => _container.UnpauseAsync(Cancel);

    public Task Send(string queue, string type, object body, string? traceParent = null)
    {
        var attributes = new Dictionary<string, MessageAttributeValue> { ["type"] = new() { DataType = "String", StringValue = type } };
        if (traceParent is not null)
        {
            attributes["traceparent"] = new() { DataType = "String", StringValue = traceParent };
        }

        return Client.SendMessageAsync(
            new SendMessageRequest(Url(queue), body as string ?? JsonSerializer.Serialize(body, JsonSerializerOptions.Web)) { MessageAttributes = attributes },
            Cancel);
    }

    /// <summary>Takes messages out of a queue until enough have come, or fails after the time given.</summary>
    public async Task<List<(string Type, JsonElement Body, string TraceParent)>> Receive(string queue, Func<JsonElement, bool> wanted, int count, int seconds = 20)
    {
        var found = new List<(string, JsonElement, string)>();
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (found.Count < count)
        {
            Assert.True(DateTime.UtcNow < end, $"{found.Count} of {count} messages came from {queue}");
            var response = await Client.ReceiveMessageAsync(
                new ReceiveMessageRequest(Url(queue)) { MaxNumberOfMessages = 10, WaitTimeSeconds = 1, MessageAttributeNames = ["All"] }, Cancel);
            foreach (var message in response.Messages ?? [])
            {
                await Client.DeleteMessageAsync(Url(queue), message.ReceiptHandle, Cancel);
                using var body = JsonDocument.Parse(message.Body);
                if (wanted(body.RootElement))
                {
                    found.Add((message.MessageAttributes["type"].StringValue, body.RootElement.Clone(), message.MessageAttributes["traceparent"].StringValue));
                }
            }
        }

        return found;
    }

    /// <summary>Messages waiting in a queue.</summary>
    public async Task<int> Depth(string queue) =>
        (await Client.GetQueueAttributesAsync(new GetQueueAttributesRequest(Url(queue), ["ApproximateNumberOfMessages"]), Cancel)).ApproximateNumberOfMessages;
}
