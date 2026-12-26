# A memory leak

**Level:** medium. Nothing hurts yet, and the clock is ticking.

## Trigger

- Fault: `{ "memory.leak": { "enabled": true, "perMinute": 200 } }`. The default is 60; here it is faster, so that minutes are enough.
- Load: `steady`
- Locally: `scripts/incident.py memory.leak:'{"perMinute":200}'`

## Symptoms

- Nobody notices anything. All the numbers are the same, except the memory.
- The memory grows in a straight line, while the traffic stays the same.

## Alerts

**1 alert from 1 service, 1 incident.**

| Alert        | Service         | How many | Where | First after | Cause or symptom |
| ------------ | --------------- | -------- | ----- | ----------- | ---------------- |
| `MemoryHigh` | `dishpatch-api` | 1        |       | 95 s        | **cause**        |

## Measured

|                                                  | before                    | during                     | after        |
| ------------------------------------------------ | ------------------------- | -------------------------- | ------------ |
| requests to the API, per second                  | 19.8                      | 20.1                       | 19.6         |
| failed requests                                  | 402: 2                    | 402: 4                     | 0            |
| p95 of `GET /api/restaurants/`                   | <= 0.01 s                 | <= 0.01 s                  | <= 0.01 s    |
| p95 of `GET /api/restaurants/{id:guid}/menu`     | <= 0.005 s                | <= 0.005 s                 | <= 0.005 s   |
| p95 of `POST /api/orders/`                       | <= 0.5 s                  | <= 0.5 s                   | <= 0.5 s     |
| payment calls                                    | approved: 93, declined: 2 | approved: 328, declined: 4 | approved: 92 |
| database connections in use, highest             | 1 of 20                   | 1 of 20                    | 0 of 20      |
| messages in `status` / its dead letters, highest | 1 / 0                     | 1 / 0                      | 0 / 0        |
| orders that became `paid`                        | 46                        | 165                        | 46           |
| orders that became `preparing`                   | 47                        | 164                        | 45           |
| orders that became `delivered`                   | 43                        | 165                        | 47           |
| menus from the cache                             | 642                       | 2141                       | 641          |
| the API's CPU, in processors                     | 0.19                      | 0.14                       | 0.11         |
| the API's memory, highest                        | 305 MB                    | 991 MB                     | 999 MB       |

The local container has no memory limit. On the platform the pod is ended with `OOMKilled` and starts again, and again. After the fault the process needs time to give the memory back.

## The real cause, and the chain

1. The process keeps memory that nobody needs any more.
2. On the platform it reaches the pod's limit. The requests of that moment are lost, the live connections move to another pod, and the line begins again at the bottom.

## Diagnosis

**A good one says:** the memory grows by about 200 MB a minute, independent of the traffic; at this speed the limit is reached in minutes; roll back the last change or start the pods again one by one to win time.

**A tempting wrong one says:**

- "More visitors need more memory." The requests per second did not change.
- After a restart: "It is repaired." The line only started again from the bottom.

## The fix

Switch the fault off; in real life: find what holds the memory. Check that the memory stays level for longer than it needed to fill up.
