# Couriers that never arrive

**Level:** easy to see, easy to blame on the wrong part.

## Trigger

- Fault: `{ "dispatch.stuck": { "enabled": true } }`
- Load: `steady`
- Locally: `scripts/incident.py dispatch.stuck`

## Symptoms

- Customers see "on the way" and nothing more. Many reload the page, because they think that the live updates are broken.
- No request fails, no queue grows, no message fails.
- Logs: nothing with the level `error`. The `dispatch-worker` is alive and ready.
- Traces: they simply end after "on the way".

## Alerts

**1 alert from 1 service, 1 incident.**

| Alert                     | Service                     | How many | Where | First after | Cause or symptom |
| ------------------------- | --------------------------- | -------- | ----- | ----------- | ---------------- |
| `DeliveriesFallingBehind` | `dishpatch-dispatch-worker` | 1        |       | 140 s       | **cause**        |

## Measured

|                                                  | before                    | during                     | after        |
| ------------------------------------------------ | ------------------------- | -------------------------- | ------------ |
| requests to the API, per second                  | 19.8                      | 20.0                       | 19.9         |
| failed requests                                  | 402: 1                    | 402: 4                     | 0            |
| p95 of `GET /api/restaurants/`                   | <= 0.01 s                 | <= 0.01 s                  | <= 0.01 s    |
| p95 of `GET /api/restaurants/{id:guid}/menu`     | <= 0.005 s                | <= 0.005 s                 | <= 0.005 s   |
| p95 of `POST /api/orders/`                       | <= 0.5 s                  | <= 0.25 s                  | <= 0.5 s     |
| payment calls                                    | approved: 99, declined: 1 | approved: 322, declined: 4 | approved: 99 |
| database connections in use, highest             | 1 of 20                   | 1 of 20                    | 0 of 20      |
| messages in `status` / its dead letters, highest | 0 / 0                     | 1 / 0                      | 0 / 0        |
| orders that became `paid`                        | 48                        | 161                        | 50           |
| orders that became `preparing`                   | 51                        | 161                        | 49           |
| orders that became `delivered`                   | 47                        | 0                          | 210          |
| menus from the cache                             | 637                       | 2144                       | 639          |
| the API's CPU, in processors                     | 0.22                      | 0.17                       | 0.15         |
| the API's memory, highest                        | 305 MB                    | 308 MB                     | 298 MB       |

## The real cause, and the chain

1. The courier's worker does everything except the last step.
2. It writes no "delivered", so the API has nothing to tell the browsers.
3. Couriers who never arrive are never free again. When it lasts longer than here, new orders find no courier either.

## Diagnosis

**A good one says:** the orders stop between "on the way" and "delivered", all of them, since one minute; the live updates of the earlier steps still come; so it is the `dispatch-worker`.

**A tempting wrong one says:**

- "SignalR is broken, the page does not change." The page would show the new status if there were one: `GET /api/orders/{id}` says the same.
- "All is well, no errors." The absence of something is the symptom: 0 deliveries.

## The fix

Switch the fault off. All the late orders are delivered at once: here 210 in the first minute. Check that `dishpatch_order_status_changes_total{status="delivered"}` grows as fast as `paid` again.
