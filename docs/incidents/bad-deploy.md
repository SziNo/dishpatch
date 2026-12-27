# A bad deploy

**Level:** easy. Nobody is hurt, and that is the finding.

## Trigger

- No fault. A commit changes `DISHPATCH_DB_HOST` of the API to a name that does not exist (`postgers`).
- Load: `steady`
- Locally: `scripts/incident.py deploy:DISHPATCH_DB_HOST=postgers`. It starts a second API with the wrong setting next to the good one, as
  a rolling update does.

## Symptoms

- The rollout does not finish: the new pod runs, but it is never ready. `/healthz` answers 200, `/readyz` answers 503 with
  `{"database":"Unhealthy"}`. So it is not restarted, and it gets no requests.
- Customers notice nothing: the old pods stay.
- Logs of the **new** pod only: "An error occurred using the connection to database 'dishpatch' on server 'tcp://postgers:5432'", with
  "Name or service not known", and "Not ready: no messages are taken from the queue status".

## Alerts

**1 alert from 1 service, 1 incident.**

| Alert               | Service         | How many | Where    | First after | Cause or symptom |
| ------------------- | --------------- | -------- | -------- | ----------- | ---------------- |
| `QueueReaderPaused` | `dishpatch-api` | 1        | `status` | 45 s        | **cause**        |

## Measured

|                                                   | before       | during                     | after                     |
| ------------------------------------------------- | ------------ | -------------------------- | ------------------------- |
| requests to the API, per second                   | 19.6         | 19.9                       | 19.8                      |
| failed requests                                   | 0            | 402: 4                     | 402: 1                    |
| p95 of `GET /api/restaurants/`                    | <= 0.01 s    | <= 0.01 s                  | <= 0.025 s                |
| p95 of `GET /api/restaurants/{id:guid}/menu`      | <= 0.005 s   | <= 0.005 s                 | <= 0.005 s                |
| p95 of `POST /api/orders/`                        | <= 0.5 s     | <= 0.5 s                   | <= 0.25 s                 |
| payment calls                                     | approved: 94 | approved: 318, declined: 4 | approved: 95, declined: 1 |
| database connections in use, highest              | 0 of 20      | 1 of 20                    | 1 of 20                   |
| messages in `kitchen` / its dead letters, highest | 0 / 0        | 1 / 0                      | 0 / 0                     |
| messages in `status` / its dead letters, highest  | 0 / 0        | 0 / 0                      | 1 / 0                     |
| orders that became `paid`                         | 46           | 159                        | 47                        |
| orders that became `preparing`                    | 49           | 159                        | 47                        |
| orders that became `delivered`                    | 46           | 155                        | 48                        |
| menus from the cache                              | 641          | 2149                       | 643                       |
| the API's CPU, in processors                      | 0.20         | 0.16                       | 0.16                      |
| the API's memory, highest                         | 305 MB       | 307 MB                     | 305 MB                    |

(The numbers are of the old API. The new one is seen only in its own logs and metrics.)

## The real cause, and the chain

1. The new pod cannot reach its database, so it is not ready and gets no HTTP requests. The old pods serve everybody.
2. A pod that is not ready takes no messages from the queue either.
3. The rollout waits until somebody looks, or until its deadline.

## Diagnosis

**A good one says:** the new version has a wrong database host; the old version serves; roll back, without a hurry.

**A tempting wrong one says:** "The database is down." The old pods use it without a problem.

## The fix

Revert the commit. Then check that the rollout is complete, and that every pod is ready.

A **missing** variable is a different story: the process stops at once with exit code 1 and the line "Invalid settings: DISHPATCH_DB_HOST is
not set".
