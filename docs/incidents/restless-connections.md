# Restless live connections

**Level:** easy to medium. It is loud and hurts nobody much.

## Trigger

- Fault: `{ "signalr.drop": { "enabled": true } }` (six times a minute, half of the live connections are ended)
- Load: `steady`
- Locally: `scripts/incident.py signalr.drop`

## Symptoms

- The page says for a moment that it is connecting again. The status still arrives, a little later.
- The load generator lost 96 live connections.
- Requests, orders and queues are as before.

## Alerts

**1 alert from 1 service, 1 incident.**

| Alert                     | Service         | How many | Where | First after | Cause or symptom |
| ------------------------- | --------------- | -------- | ----- | ----------- | ---------------- |
| `LiveConnectionsUnstable` | `dishpatch-api` | 1        |       | 90 s        | **cause**        |

## Measured

|                                                  | before                    | during                     | after        |
| ------------------------------------------------ | ------------------------- | -------------------------- | ------------ |
| requests to the API, per second                  | 19.6                      | 20.0                       | 19.7         |
| failed requests                                  | 402: 1                    | 402: 2                     | 0            |
| p95 of `GET /api/restaurants/`                   | <= 0.01 s                 | <= 0.01 s                  | <= 0.01 s    |
| p95 of `GET /api/restaurants/{id:guid}/menu`     | <= 0.005 s                | <= 0.005 s                 | <= 0.005 s   |
| p95 of `POST /api/orders/`                       | <= 0.25 s                 | <= 0.25 s                  | <= 0.5 s     |
| payment calls                                    | approved: 92, declined: 1 | approved: 323, declined: 2 | approved: 96 |
| database connections in use, highest             | 0 of 20                   | 2 of 20                    | 0 of 20      |
| messages in `status` / its dead letters, highest | 0 / 0                     | 2 / 0                      | 2 / 0        |
| orders that became `paid`                        | 45                        | 162                        | 48           |
| orders that became `preparing`                   | 47                        | 161                        | 48           |
| orders that became `delivered`                   | 43                        | 162                        | 45           |
| menus from the cache                             | 638                       | 2139                       | 639          |
| the API's CPU, in processors                     | 0.17                      | 0.13                       | 0.12         |
| the API's memory, highest                        | 306 MB                    | 311 MB                     | 296 MB       |

## The real cause, and the chain

1. The server ends connections.
2. Each browser waits a few seconds and connects again; while it waits, the page asks for the order itself.

## Diagnosis

**A good one says:** the live connections end on the server's side, far too early; orders and payments are not touched; low priority, but the reconnects are extra load.

**A tempting wrong one says:**

- "The pods are starting again." Then `ProcessRestarted` would fire, and all connections of a pod would end at the same moment.
- "The gateway's timeout is too short." Then the connections would end at the same age, not at random.

## The fix

Switch the fault off. Check that `signalr_server_active_connections` is steady.
