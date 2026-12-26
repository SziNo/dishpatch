using System.Diagnostics;
using System.Text.Json;
using Amazon.SQS;
using Dishpatch.Data;
using Dishpatch.Data.Model;
using Dishpatch.Shared.Management;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Dishpatch.Messaging;

public static class MessagingExtensions
{
    /// <summary>The outbox relay, the consumer with its handler, and the queues' metrics.</summary>
    /// <param name="schema">One of <see cref="DatabaseSchemas"/>: where the service's own outbox is.</param>
    /// <param name="readyNeedsQueue">
    /// For a worker, which can do nothing without its queue: a wrong URL then stops a rollout. Not
    /// for api, which still has much to do.
    /// </param>
    public static void AddMessaging<THandler>(this IServiceCollection services, QueueSettings settings, string schema, bool readyNeedsQueue)
        where THandler : class, IMessageHandler
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(settings);
        services.AddSingleton(new OutboxSchema(schema));
        services.AddSingleton<IAmazonSQS>(_ => settings.CreateClient());
        services.AddScoped<IMessageHandler, THandler>();
        services.AddSingleton<QueueWatcher>();
        services.AddSingleton<IQueueDepths>(provider => provider.GetRequiredService<QueueWatcher>());
        services.AddHostedService(provider => provider.GetRequiredService<QueueWatcher>());
        services.AddHostedService<OutboxRelay>();
        services.AddSingleton<DependencyPause>();
        services.AddSingleton<ReadinessGate>();
        services.AddHostedService<QueueConsumer>();
        if (readyNeedsQueue)
        {
            services.AddHealthChecks().Add(new("queue", provider => provider.GetRequiredService<QueueWatcher>(), null, [ManagementPort.ReadyTag]));
        }
    }

    /// <summary>Puts a message into the outbox. It goes out when the caller's transaction is committed.</summary>
    public static void AddMessage<TOutbox>(this DishpatchDbContext database, string type, object message, DateTimeOffset now)
        where TOutbox : OutboxMessage, new() => database.Add(new TOutbox
        {
            Type = type,
            Payload = JsonSerializer.Serialize(message, MessageJson.Options),
            TraceParent = Activity.Current?.Id,
            CreatedAt = now,
        });
}
