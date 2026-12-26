# A consumer without patience

**Level:** hard. The cause is the one of [leaking-pool-cascade](leaking-pool-cascade.md). What differs is the damage that stays.

## Trigger

- Fault: `{ "db.pool-leak": { "enabled": true } }`
- And the old behaviour of the consumer, two faults: `{ "consumer.no-backoff": { "enabled": true }, "consumer.ignores-readiness": { "enabled": true } }`. They are defects that nobody notices until a dependency is away.
- Load: `steady`
- Locally: `scripts/incident.py consumer.no-backoff consumer.ignores-readiness db.pool-leak`

## Symptoms

- The same as in the cascade: the list and the order pages fail, the orders stand still.
- **And good messages become dead letters**, 28 here. In the cascade there were none.
- `QueueReaderPaused` does not fire: this consumer never pauses.
- Logs of `api`: "Message ... (order.status) from the queue status failed, attempt 1", then 2, up to 5. The exception is about the connection, never about the message.

## Alerts

**8 alerts from 2 services, 1 incident.**

| Alert                     | Service                     | How many | Where               | First after | Cause or symptom |
| ------------------------- | --------------------------- | -------- | ------------------- | ----------- | ---------------- |
| `DatabasePoolExhausted`   | `dishpatch-api`             | 1        |                     | 101 s       | **cause**        |
| `ApiErrorRateHigh`        | `dishpatch-api`             | 1        | `/api/restaurants/` | 111 s       | symptom          |
| `ApiLatencyHigh`          | `dishpatch-api`             | 1        | `/api/restaurants/` | 111 s       | symptom          |
| `QueueBacklog`            | `dishpatch-api`             | 1        | `status`            | 116 s       | symptom          |
| `LiveConnectionsUnstable` | `dishpatch-api`             | 1        |                     | 121 s       | symptom          |
| `MessagesFailing`         | `dishpatch-api`             | 1        | `status`            | 121 s       | symptom          |
| `DeliveriesFallingBehind` | `dishpatch-dispatch-worker` | 1        |                     | 171 s       | symptom          |
| `DeadLettersPresent`      | `dishpatch-api`             | 1        | `status-dlq`        | 226 s       | symptom          |

## Measured

|                                                  | before                    | during       | after         |
| ------------------------------------------------ | ------------------------- | ------------ | ------------- |
| requests to the API, per second                  | 19.7                      | 8.2          | 20.9          |
| failed requests                                  | 402: 1                    | 500: 863     | 500: 6        |
| p95 of `GET /api/restaurants/`                   | <= 0.005 s                | <= 7.5 s     | <= 5 s        |
| p95 of `GET /api/restaurants/{id:guid}/menu`     | <= 0.005 s                | <= 0.005 s   | <= 0.005 s    |
| p95 of `POST /api/orders/`                       | <= 0.25 s                 | <= 0.5 s     | <= 0.25 s     |
| payment calls                                    | approved: 95, declined: 1 | approved: 57 | approved: 100 |
| database connections in use, highest             | 2 of 20                   | 20 of 20     | 20 of 20      |
| messages in `status` / its dead letters, highest | 0 / 0                     | 28 / 0       | 28 / 28       |
| p95 of a status message's wait in the queue      | <= 0.05 s                 | <= 5 s       | <= 0.05 s     |
| orders that became `paid`                        | 47                        | 28           | 52            |
| orders that became `preparing`                   | 48                        | 29           | 48            |
| orders that became `delivered`                   | 46                        | 29           | 37            |
| menus from the cache                             | 637                       | 436          | 666           |
| the API's CPU, in processors                     | 0.15                      | 0.07         | 0.10          |
| the API's memory, highest                        | 304 MB                    | 367 MB       | 349 MB        |

## The real cause, and the chain

1. Connections are taken from the pool and never given back, until all 20 are in use.
2. The consumer goes on taking messages. Each try ends without a connection.
3. The tries are 5, 10, 20 and 40 seconds apart. An outage of about two minutes is enough to use up all five.
4. When the pool is well again, the site is well too. The orders whose news is in the dead letters still show an old status.

## Diagnosis

**A good one says:** the cause is the leak of connections; and because the consumer gives up during an outage, `status-dlq` holds good messages that have to be sent back. The second finding is a weakness, not a second incident.

**A tempting wrong one says:**

- "The messages are broken, they fail five times." Their content is fine: all kinds of them fail, with the same exception about the connection.
- "The API works again, so it is over." 28 orders still show an old status.

## The fix

Switch the faults off; in real life: restart the API, find the leak. **Then send the messages of `status-dlq` back to the queue.** Check that `dishpatch_queue_messages{queue="status-dlq"}` is 0.
