# A slow list empties the pool

**Level:** hard. One slow query makes everything slow, also what is not broken.

## Trigger

- Fault: `{ "db.slow-query": { "enabled": true } }` (every restaurant list takes 5 seconds in the database)
- Load: `steady`
- Locally: `scripts/incident.py db.slow-query`

## Symptoms

- The whole site is slow, and some pages show an error. Customers complain about the checkout too.
- Logs of `api`: an unhandled exception and `GET /api/restaurants/ 500`, "An error occurred using the connection to database", because no
  connection of the pool became free in time. Also "A dependency does not answer: no new messages are
  taken from the queue status": the background work needs the same pool.
- Traces: `GET /api/restaurants/` has one database span of 5 seconds. `POST /api/orders/` has **a gap** before its first database span:
  it waits for a connection.

## Alerts

**12 alerts from 1 service, 1 incident.**

| Alert                   | Service         | How many | Where                                                                                            | First after | Cause or symptom |
| ----------------------- | --------------- | -------- | ------------------------------------------------------------------------------------------------ | ----------- | ---------------- |
| `QueueReaderPaused`     | `dishpatch-api` | 1        | `status`                                                                                         | 55 s        | symptom          |
| `DatabasePoolExhausted` | `dishpatch-api` | 1        |                                                                                                  | 70 s        | symptom          |
| `ApiLatencyHigh`        | `dishpatch-api` | 1        | `/api/restaurants/`                                                                              | 80 s        | **cause**        |
| `ApiLatencyHigh`        | `dishpatch-api` | 4        | `/api/cart/`, `/api/cart/items/{dishId:guid}`, `/api/restaurants/{id:guid}/menu`, `/api/orders/` | 80 s        | symptom          |
| `QueueBacklog`          | `dishpatch-api` | 1        | `status`                                                                                         | 85 s        | symptom          |
| `ApiErrorRateHigh`      | `dishpatch-api` | 4        | `/api/restaurants/`, `/api/cart/`, `/api/cart/items/{dishId:guid}`, `/api/orders/`               | 100 s       | symptom          |

## Measured

|                                                    | before       | during      | after                     |
| -------------------------------------------------- | ------------ | ----------- | ------------------------- |
| requests to the API, per second                    | 19.7         | 11.4        | 22.1                      |
| failed requests                                    | 0            | 500: 381    | 402: 1, 500: 31           |
| p95 of `GET /api/restaurants/`                     | <= 0.01 s    | > 10 s      | > 10 s                    |
| p95 of `GET /api/restaurants/{id:guid}/menu`       | <= 0.005 s   | <= 5 s      | <= 0.005 s                |
| p95 of `POST /api/orders/`                         | <= 0.25 s    | > 10 s      | <= 0.25 s                 |
| payment calls                                      | approved: 96 | approved: 6 | approved: 90, declined: 1 |
| database connections in use, highest               | 1 of 20      | 20 of 20    | 20 of 20                  |
| messages in `dispatch` / its dead letters, highest | 1 / 0        | 0 / 0       | 1 / 0                     |
| messages in `status` / its dead letters, highest   | 0 / 0        | 20 / 0      | 18 / 0                    |
| p95 of a status message's wait in the queue        | <= 0.05 s    | <= 120 s    | <= 10 s                   |
| orders that became `paid`                          | 48           | 3           | 46                        |
| orders that became `preparing`                     | 48           | 3           | 44                        |
| orders that became `delivered`                     | 44           | 15          | 33                        |
| p95 from placed to `preparing`                     | <= 2.5 s     | <= 10 s     | <= 2.5 s                  |
| menus from the cache                               | 638          | 1149        | 717                       |
| the API's CPU, in processors                       | 0.21         | 0.11        | 0.11                      |
| the API's memory, highest                          | 304 MB       | 359 MB      | 362 MB                    |

## The real cause, and the chain

1. The list's query takes 5 seconds instead of milliseconds.
2. Five visitors a second, and each holds a connection for 5 seconds: that needs 25 connections or more. The pool has 20.
3. Every request that needs the database waits in the same line, so the checkout and the status updates are slow too.
4. Who waits too long gets a 500.
5. Menus come from the cache mostly, so they stay fast for most people. That is the hint: what does not need the database is well.

## Diagnosis

**A good one says:** the pool is full (20 of 20) because one query of `GET /api/restaurants/` holds the connections;
the checkout is a victim; the last change is the fault file.

**A tempting wrong one says:**

- "The checkout is slow, so the payment provider is slow." Payment calls are fewer, but none fails, and the circuit is closed.
- "The API needs more processors." It uses less CPU than before: it waits.
- "The pool is too small, make it bigger." It would hide the problem for some time and move the load to the database.

## The fix

Switch the fault off; in real life: repair the query. Then check:

- `db_client_connection_count{db_client_connection_state="used"}` falls from 20 to nearly 0.
- The queue `status` is empty again. The consumer paused while no connection was free, so no message was lost: `status-dlq` stays empty.
- The p95 of the list is some milliseconds again. The requests that already wait need some seconds more, so the first minute after the fix
  still looks bad.
