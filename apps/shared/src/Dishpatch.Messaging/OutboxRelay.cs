using System.Diagnostics;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Dishpatch.Messaging;

/// <summary>
/// Sends the messages of the service's outbox. A row is marked only after SQS has taken it: if the
/// process dies in between, the message goes out twice, never zero times. So every consumer
/// must bear a message that comes again.
/// </summary>
internal sealed partial class OutboxRelay(
    NpgsqlDataSource database, IAmazonSQS sqs, QueueSettings queues, OutboxSchema schema, TimeProvider time, ILogger<OutboxRelay> logger)
    : PollingLoop(TimeSpan.FromMilliseconds(250), logger)
{
    /// <summary>The most that SQS takes in one call.</summary>
    private const int BatchSize = 10;

    private DateTimeOffset _nextMeasure;
    private DateTimeOffset _nextCleanUp;

    protected override async Task<bool> RunOnce(CancellationToken stopping)
    {
        await using var connection = await database.OpenConnectionAsync(stopping);
        // Before the sending: when SQS is away, the growing outbox is what the metrics must show.
        await Measure(connection, stopping);
        await using var transaction = await connection.BeginTransactionAsync(stopping);
        var rows = await Take(connection, stopping);
        var failed = 0;
        foreach (var group in rows.GroupBy(row => QueueInfo.For(row.Type)))
        {
            failed += await Send(connection, queues.Sends.Single(queue => queue.Name == group.Key), [.. group]);
        }

        await transaction.CommitAsync(CancellationToken.None);
        await CleanUp(connection, stopping);
        return failed > 0
            ? throw new InvalidOperationException($"SQS refused {failed} messages")
            : rows.Count == BatchSize;
    }

    /// <summary>Rows another copy is just sending are skipped, not waited for.</summary>
    private async Task<List<Row>> Take(NpgsqlConnection connection, CancellationToken stopping)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT id, type, payload::text, trace_parent, created_at FROM {schema.Name}.outbox_messages
            WHERE published_at IS NULL ORDER BY created_at LIMIT {BatchSize} FOR UPDATE SKIP LOCKED
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(stopping);
        var rows = new List<Row>();
        while (await reader.ReadAsync(stopping))
        {
            rows.Add(new Row(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                await reader.IsDBNullAsync(3, stopping) ? null : reader.GetString(3)));
        }

        return rows;
    }

    /// <returns>How many SQS did not take.</returns>
    private async Task<int> Send(NpgsqlConnection connection, QueueInfo queue, List<Row> rows)
    {
        var spans = rows.ConvertAll(row => MessagingTelemetry.Start($"publish {row.Type}", ActivityKind.Producer, row.TraceParent));
        try
        {
            var entries = rows.Select((row, index) => new SendMessageBatchRequestEntry(row.Id.ToString("N"), row.Payload)
            {
                MessageAttributes = new Dictionary<string, MessageAttributeValue>
                {
                    [ReceivedMessage.TypeAttribute] = Text(row.Type),
                    // The span's id, so the consumer's span is its child: one order is one trace.
                    [ReceivedMessage.TraceAttribute] = Text(spans[index].Id!),
                },
            });
            Activity.Current = null; // the batch belongs to no single order
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var response = await sqs.SendMessageBatchAsync(new SendMessageBatchRequest(queue.Url, [.. entries]), timeout.Token);
            var sent = (response.Successful ?? []).Select(entry => Guid.ParseExact(entry.Id, "N")).ToArray();
            await using var command = new NpgsqlCommand(
                $"UPDATE {schema.Name}.outbox_messages SET published_at = $1 WHERE id = ANY($2)", connection)
            {
                Parameters = { new() { Value = time.GetUtcNow() }, new() { Value = sent } },
            };
            await command.ExecuteNonQueryAsync(CancellationToken.None);
            foreach (var row in rows.Where(row => sent.Contains(row.Id)))
            {
                MessagingTelemetry.Published.Add(1, new("queue", queue.Name), new("type", row.Type));
            }

            foreach (var refused in response.Failed ?? [])
            {
                Refused(logger, refused.Id, queue.Name, refused.Code);
            }

            return rows.Count - sent.Length;
        }
        finally
        {
            spans.ForEach(span => span.Dispose());
        }
    }

    private async Task Measure(NpgsqlConnection connection, CancellationToken stopping)
    {
        if (time.GetUtcNow() < _nextMeasure)
        {
            return;
        }

        _nextMeasure = time.GetUtcNow().AddSeconds(5);
        await using var command = new NpgsqlCommand(
            $"SELECT count(*), min(created_at) FROM {schema.Name}.outbox_messages WHERE published_at IS NULL", connection);
        await using var reader = await command.ExecuteReaderAsync(stopping);
        await reader.ReadAsync(stopping);
        var age = await reader.IsDBNullAsync(1, stopping) ? TimeSpan.Zero : time.GetUtcNow() - reader.GetFieldValue<DateTimeOffset>(1);
        MessagingTelemetry.SetOutbox(reader.GetInt64(0), Math.Max(age.TotalSeconds, 0));
    }

    /// <summary>Once an hour. The sent rows are kept for a day, to look at after an incident.</summary>
    private async Task CleanUp(NpgsqlConnection connection, CancellationToken stopping)
    {
        var now = time.GetUtcNow();
        if (now < _nextCleanUp)
        {
            return;
        }

        await using var command = new NpgsqlCommand($"DELETE FROM {schema.Name}.outbox_messages WHERE published_at < $1", connection)
        {
            Parameters = { new() { Value = now.AddDays(-1) } },
        };
        await command.ExecuteNonQueryAsync(stopping);
        _nextCleanUp = now.AddHours(1);
    }

    private static MessageAttributeValue Text(string value) => new() { DataType = "String", StringValue = value };

    [LoggerMessage(Level = LogLevel.Error, Message = "SQS refused message {MessageId} for the queue {Queue}: {Code}")]
    private static partial void Refused(ILogger logger, string messageId, string queue, string code);

    private sealed record Row(Guid Id, string Type, string Payload, string? TraceParent);
}

/// <summary>The schema of the service's own outbox. A constant from the code, never input.</summary>
internal sealed record OutboxSchema(string Name);
