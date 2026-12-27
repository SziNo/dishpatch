# A slow kitchen

**Level:** medium. The symptom is in the API's numbers, the cause is in a worker.

## Trigger

- Fault: `{ "kitchen.slow": { "enabled": true } }` (each message takes 20 seconds)
- Load: `steady`
- Locally: `scripts/incident.py kitchen.slow`

## Symptoms

- Customers have paid, but their order stays "paid" for a long time. The site itself is fast, and no request fails.
- Logs: nothing with the level `error`. The `kitchen-worker` is alive and ready.
- Traces: the kitchen's span takes 20 seconds, and in front of it there may be a long gap: the wait in the queue.

## Alerts

**2 alerts from 1 service, 1 incident.**

| Alert             | Service                    | How many | Where     | First after | Cause or symptom |
| ----------------- | -------------------------- | -------- | --------- | ----------- | ---------------- |
| `QueueBacklog`    | `dishpatch-kitchen-worker` | 1        | `kitchen` | 90 s        | **cause**        |
| `OrdersStartLate` | `dishpatch-kitchen-worker` | 1        |           | 110 s       | symptom          |

## Measured

|                                                   | before       | during                     | after                      |
| ------------------------------------------------- | ------------ | -------------------------- | -------------------------- |
| requests to the API, per second                   | 19.6         | 20.0                       | 19.8                       |
| failed requests                                   | 0            | 402: 2                     | 402: 2                     |
| p95 of `GET /api/restaurants/`                    | <= 0.01 s    | <= 0.01 s                  | <= 0.01 s                  |
| p95 of `GET /api/restaurants/{id:guid}/menu`      | <= 0.005 s   | <= 0.005 s                 | <= 0.005 s                 |
| p95 of `POST /api/orders/`                        | <= 0.5 s     | <= 0.5 s                   | <= 0.25 s                  |
| payment calls                                     | approved: 95 | approved: 294, declined: 2 | approved: 124, declined: 2 |
| database connections in use, highest              | 2 of 20      | 2 of 20                    | 1 of 20                    |
| messages in `kitchen` / its dead letters, highest | 0 / 0        | 32 / 0                     | 32 / 0                     |
| messages in `status` / its dead letters, highest  | 1 / 0        | 4 / 0                      | 0 / 0                      |
| oldest message in `kitchen`, highest              | 0 s          | 22 s                       | 20 s                       |
| orders that became `paid`                         | 47           | 162                        | 47                         |
| orders that became `preparing`                    | 46           | 132                        | 77                         |
| orders that became `delivered`                    | 42           | 140                        | 69                         |
| p95 from placed to `preparing`                    | <= 2.5 s     | <= 45 s                    | <= 45 s                    |
| menus from the cache                              | 640          | 2148                       | 644                        |
| the API's CPU, in processors                      | 0.22         | 0.17                       | 0.18                       |
| the API's memory, highest                         | 304 MB       | 308 MB                     | 297 MB                     |

## The real cause, and the chain

1. The kitchen's worker needs 20 seconds for each message instead of milliseconds.
2. It handles only a limited number of messages at a time, so more orders come in than go out, and the queue grows.
3. Every later step comes later: preparing, the courier, the delivery. The queue of `dispatch` is empty, because nothing arrives there.

## Diagnosis

**A good one says:** the wait is at the kitchen: its messages take 20 seconds, the ones of the other queues do not; nothing is lost; the last
change is the fault file.

**A tempting wrong one says:**

- "There are not enough couriers", because deliveries fall. The couriers have nothing to do.
- "More copies of the kitchen will solve it." The queue would shrink, but each order would still need 20 seconds more. It helps for the
  moment and does not explain anything.

## The fix

Switch the fault off. Then check:

- `dishpatch_queue_oldest_age_seconds{queue="kitchen"}` falls to 0.
- `dishpatch_order_time_to_status_seconds{status="preparing"}` is small again **for new orders**. The ones that waited still come through, so
  the p95 stays high for a while after the fix.
