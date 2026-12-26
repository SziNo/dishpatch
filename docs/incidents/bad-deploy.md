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
- Alerts that should fire: `DeploymentNotProgressing`, and nothing else.
- Logs of the **new** pod only: "An error occurred using the connection to database 'dishpatch' on server 'tcp://postgers:5432'", with
  "Name or service not known", and "Not ready: no messages are taken from the queue status".

## Measured

|                                                  | before       | during       | after        |
| ------------------------------------------------ | ------------ | ------------ | ------------ |
| requests to the API, per second                  | 19.4         | 20.0         | 20.1         |
| failed requests                                  | 0            | 0            | 0            |
| p95 of `GET /api/restaurants/`                   | <= 0.005 s   | <= 0.005 s   | <= 0.01 s    |
| p95 of `GET /api/restaurants/{id:guid}/menu`     | <= 0.005 s   | <= 0.005 s   | <= 0.005 s   |
| p95 of `POST /api/orders/`                       | <= 0.5 s     | <= 0.5 s     | <= 0.25 s    |
| payment calls                                    | approved: 44 | approved: 97 | approved: 78 |
| messages in `status` / its dead letters, highest | 0 / 0        | 0 / 0        | 0 / 0        |
| p95 of a status message's wait in the queue      | <= 0.05 s    | <= 0.05 s    | <= 0.05 s    |
| orders that became `paid`                        | 22           | 50           | 38           |
| orders that became `preparing`                   | 22           | 48           | 39           |
| orders that became `delivered`                   | 22           | 45           | 41           |
| p95 from placed to `preparing`                   | <= 2.5 s     | <= 2.5 s     | <= 2.5 s     |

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
