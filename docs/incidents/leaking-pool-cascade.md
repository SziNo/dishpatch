# A cascade: connections that never come back

**Level:** hard. One mistake in one service, symptoms in all parts of the system. **The first alert is not the cause.**

## Trigger

- Fault: `{ "db.pool-leak": { "enabled": true } }` (every two seconds one connection is taken from the pool and not given back)
- Load: `steady`
- Locally: `scripts/incident.py db.pool-leak`

## Symptoms

- For 40 seconds nothing at all. Then the restaurant list and every order page fail, and the status of the orders stands still.
- Menus are as fast as ever: they come from the cache.
- Logs of `api`: "An error occurred using the connection to database", `GET /api/restaurants/ 500` after five seconds, "Error when dispatching 'OnConnectedAsync' on hub", and "Not ready: no messages are taken from the queue status".
- Traces: requests that end after 5 seconds without a single database span.

## Alerts

**8 alerts from 2 services, 1 incident.**

| Alert                     | Service                     | How many | Where               | First after | Cause or symptom |
| ------------------------- | --------------------------- | -------- | ------------------- | ----------- | ---------------- |
| `QueueReaderPaused`       | `dishpatch-api`             | 1        | `status`            | 85 s        | symptom          |
| `DatabasePoolExhausted`   | `dishpatch-api`             | 1        |                     | 105 s       | **cause**        |
| `QueueBacklog`            | `dishpatch-api`             | 1        | `status`            | 115 s       | symptom          |
| `ApiErrorRateHigh`        | `dishpatch-api`             | 1        | `/api/restaurants/` | 115 s       | symptom          |
| `ApiLatencyHigh`          | `dishpatch-api`             | 1        | `/api/restaurants/` | 115 s       | symptom          |
| `LiveConnectionsUnstable` | `dishpatch-api`             | 1        |                     | 125 s       | symptom          |
| `QueueMessagesOld`        | `dishpatch-api`             | 1        | `status`            | 130 s       | symptom          |
| `DeliveriesFallingBehind` | `dishpatch-dispatch-worker` | 1        |                     | 165 s       | symptom          |

## Measured

|                                                  | before                    | during       | after                     |
| ------------------------------------------------ | ------------------------- | ------------ | ------------------------- |
| requests to the API, per second                  | 19.7                      | 8.4          | 20.4                      |
| failed requests                                  | 402: 2                    | 500: 864     | 402: 1, 500: 9            |
| p95 of `GET /api/restaurants/`                   | <= 0.005 s                | <= 7.5 s     | <= 5 s                    |
| p95 of `GET /api/restaurants/{id:guid}/menu`     | <= 0.005 s                | <= 0.005 s   | <= 0.005 s                |
| p95 of `POST /api/orders/`                       | <= 0.25 s                 | <= 0.5 s     | <= 0.25 s                 |
| payment calls                                    | approved: 92, declined: 2 | approved: 64 | approved: 95, declined: 1 |
| database connections in use, highest             | 1 of 20                   | 20 of 20     | 20 of 20                  |
| messages in `status` / its dead letters, highest | 0 / 0                     | 50 / 0       | 85 / 0                    |
| p95 of a status message's wait in the queue      | <= 0.05 s                 | <= 0.05 s    | <= 300 s                  |
| orders that became `paid`                        | 45                        | 34           | 46                        |
| orders that became `preparing`                   | 44                        | 32           | 49                        |
| orders that became `delivered`                   | 45                        | 31           | 46                        |
| menus from the cache                             | 639                       | 443          | 656                       |
| the API's CPU, in processors                     | 0.15                      | 0.07         | 0.10                      |
| the API's memory, highest                        | 310 MB                    | 358 MB       | 338 MB                    |

With one local API there is nobody else to take the traffic. On the platform the pods are not ready one after the other, and the last ones get all of it.

## The real cause, and the chain

1. Connections are taken from the pool and never given back. After 40 seconds the pool of 20 is empty.
2. Everything in the API that needs the database fails: lists, checkouts, and the readiness check.
3. Because the API is not ready, it takes no status messages. The queue `status` grows, although the kitchen and the couriers work well.
4. The orders look as if they stood still, and the deliveries seem to fall behind.
5. A new live connection needs the database too. It fails, and the browsers try again and again.

## Diagnosis

**A good one says:** **it names the cause, not the loudest symptom.** All 20 connections of the API are in use while it handles **fewer** requests than before, and the number only ever grew: a leak. The queue, the deliveries and the live connections are consequences.

**A tempting wrong one says:**

- "The queue's reader has stopped, that was the first alert." It stopped because it cannot reach the database.
- "The database is down." The workers use the same server without a problem.
- "The couriers are late." They delivered; only the news about it is waiting.
- "There is a slow query." In [slow-list-empty-pool](slow-list-empty-pool.md) the traces show it. Here there is no long query, and `pg_stat_activity` shows 20 sessions of `dishpatch_api` that are `idle`.

## The fix

Switch the fault off; in real life: restart the API to get the connections back, then find the code that does not return them. Check that the used connections are near 0, and that the queue `status` is empty.
