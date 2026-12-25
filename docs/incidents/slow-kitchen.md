# A slow kitchen

**Level:** medium. The symptom is in the API's numbers, the cause is in a worker.

## Trigger

- Fault: `{ "kitchen.slow": { "enabled": true } }` (each message takes 20 seconds)
- Load: `steady`
- Locally: `scripts/incident.py kitchen.slow`

## Symptoms

- Customers have paid, but their order stays "paid" for a long time. The site itself is fast, and no request fails.
- Alerts that should fire: `KitchenQueueSlow`, `OrderTimeToPreparingHigh`.
- Logs: nothing with the level `error`. The `kitchen-worker` is alive and ready.
- Traces: the kitchen's span takes 20 seconds, and in front of it there may be a long gap: the wait in the queue.

## Measured

|                                                    | before       | during                    | after                     |
| -------------------------------------------------- | ------------ | ------------------------- | ------------------------- |
| requests to the API, per second                    | 20.0         | 20.1                      | 19.6                      |
| failed requests                                    | 0            | 402: 1                    | 402: 1                    |
| p95 of `GET /api/restaurants/`                     | <= 0.01 s    | <= 0.01 s                 | <= 0.005 s                |
| p95 of `GET /api/restaurants/{id:guid}/menu`       | <= 0.005 s   | <= 0.005 s                | <= 0.005 s                |
| p95 of `POST /api/orders/`                         | <= 0.25 s    | <= 0.25 s                 | <= 0.25 s                 |
| payment calls                                      | approved: 49 | approved: 71, declined: 1 | approved: 95, declined: 1 |
| messages in `kitchen` / its dead letters, highest  | 0 / 0        | 28 / 0                    | 28 / 0                    |
| messages in `dispatch` / its dead letters, highest | 0 / 0        | 0 / 0                     | 0 / 0                     |
| messages in `status` / its dead letters, highest   | 0 / 0        | 2 / 0                     | 7 / 0                     |
| oldest message in `kitchen`, highest               | 0 s          | 18 s                      | 20 s                      |
| orders that became `paid`                          | 25           | 50                        | 33                        |
| orders that became `preparing`                     | 24           | 21                        | 62                        |
| orders that became `delivered`                     | 22           | 27                        | 53                        |
| p95 from placed to `preparing`                     | <= 2.5 s     | <= 45 s                   | <= 45 s                   |
| menus from the cache                               | 319          | 644                       | 480                       |
| the API's CPU, in processors                       | 0.12         | 0.09                      | 0.12                      |
| the API's memory, highest                          | 273 MB       | 273 MB                    | 288 MB                    |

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
