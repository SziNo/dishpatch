using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Amazon.SQS;
using Dishpatch.Messaging.Messages;
using Dishpatch.Shared.Settings;

namespace Dishpatch.Messaging;

/// <summary>A queue. Its name is a metric label; its URL is a setting, because it holds an account id.</summary>
public sealed record QueueInfo(string Name, string Url, string? DeadLetterUrl)
{
    public const string Kitchen = "kitchen";
    public const string Dispatch = "dispatch";
    public const string Status = "status";

    /// <summary>Which queue a type of message goes to.</summary>
    internal static string For(string messageType) => messageType switch
    {
        OrderPaid.Type or KitchenCommand.Type => Kitchen,
        OrderReady.Type => Dispatch,
        OrderStatusChanged.Type => Status,
        _ => throw new ArgumentOutOfRangeException(nameof(messageType)),
    };

    public static QueueInfo Read(SettingsReader reader, string name)
    {
        var variable = $"DISHPATCH_QUEUE_{name.ToUpperInvariant()}_URL";
        var url = reader.OptionalHttpUrl(variable);
        reader.Require(url is not null, $"{variable} must be set");
        return new QueueInfo(
            name,
            url?.OriginalString ?? "",
            reader.OptionalHttpUrl($"DISHPATCH_QUEUE_{name.ToUpperInvariant()}_DLQ_URL")?.OriginalString);
    }
}

/// <summary>The queues one service uses.</summary>
/// <param name="Consumes">The one it reads.</param>
/// <param name="Sends">The ones it writes to.</param>
/// <param name="Watches">The ones whose depth it measures.</param>
/// <param name="RetrySeconds">The wait after the first failure of a message; it doubles after each one.</param>
/// <param name="HoldSeconds">How long a message is kept and tried again when a dependency is away.</param>
public sealed record QueueSettings(QueueInfo Consumes, IReadOnlyList<QueueInfo> Sends, IReadOnlyList<QueueInfo> Watches, int RetrySeconds, int HoldSeconds)
{
    /// <param name="watches">Besides the one it reads.</param>
    public static QueueSettings Read(SettingsReader reader, string consumes, string[] sends, params string[] watches)
    {
        var queues = sends.Union(watches).Append(consumes).ToDictionary(name => name, name => QueueInfo.Read(reader, name));
        return new QueueSettings(
            queues[consumes],
            [.. sends.Select(name => queues[name])],
            [.. watches.Append(consumes).Select(name => queues[name])],
            reader.WholeNumber("DISHPATCH_QUEUE_RETRY_SECONDS", 5, 0, 300),
            reader.WholeNumber("DISHPATCH_QUEUE_HOLD_SECONDS", 180, 0, 3600));
    }

    /// <summary>
    /// The endpoint and the region come from the queue's URL, so they cannot contradict it, and the
    /// local emulator needs no setting of its own. The credentials come from the SDK's default chain.
    /// </summary>
    internal AmazonSQSClient CreateClient()
    {
        var url = new Uri(Consumes.Url);
        var region = Regex.Match(url.Host, @"^sqs\.([a-z0-9-]+)\.amazonaws\.com");
        return new AmazonSQSClient(new AmazonSQSConfig
        {
            ServiceURL = url.GetLeftPart(UriPartial.Authority),
            AuthenticationRegion = region.Success ? region.Groups[1].Value : "local",
            // Longer than a receive waits for a message.
            Timeout = TimeSpan.FromSeconds(10),
            MaxErrorRetry = 2,
        });
    }
}

/// <summary>The form of a message's body.</summary>
public static class MessageJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };
}
