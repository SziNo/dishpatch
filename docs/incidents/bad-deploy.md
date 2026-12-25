# A bad deploy

**Level:** easy to find, but it is not as harmless as it looks.

## Trigger

- No fault. A commit changes `DISHPATCH_DB_HOST` of the API to a name that does not exist (`postgers`).
- Load: `steady`
- Locally: `scripts/incident.py deploy DISHPATCH_DB_HOST=postgers`. It starts a second API with the wrong setting next to the good one, as a rolling
  update does.

## Symptoms

- The rollout does not finish: the new pod runs, but it is never ready. `/healthz` answers 200, `/readyz` answers 503 with
  `{"database":"Unhealthy"}`. So it is not restarted, and it gets no requests.
- The site works, because the old pods stay. **But customers see the status of some orders late.**
- Alerts that should fire: `DeploymentNotProgressing`, `StatusQueueGrowing`.
- `dishpatch_message_wait_seconds` does **not** show it: it counts only the first try, and that one was quick.
- Logs of the **new** pod only: "An error occurred using the connection to database 'dishpatch' on server 'tcp://postgers:5432'", with
  "Name or service not known", and "Message ... (order.status) from the queue status failed".

## Measured

|                                                  | before       | during       | after                     |
| ------------------------------------------------ | ------------ | ------------ | ------------------------- |
| requests to the API, per second                  | 19.7         | 20.1         | 20.1                      |
| failed requests                                  | 0            | 0            | 402: 1                    |
| p95 of `GET /api/restaurants/`                   | <= 0.01 s    | <= 0.01 s    | <= 0.01 s                 |
| p95 of `GET /api/restaurants/{id:guid}/menu`     | <= 0.005 s   | <= 0.005 s   | <= 0.005 s                |
| p95 of `POST /api/orders/`                       | <= 0.5 s     | <= 0.5 s     | <= 0.25 s                 |
| payment calls                                    | approved: 47 | approved: 99 | approved: 74, declined: 1 |
| messages in `status` / its dead letters, highest | 0 / 0        | 42 / 0       | 33 / 0                    |
| p95 of a status message's wait in the queue      | <= 0.05 s    | <= 0.05 s    | <= 0.05 s                 |
| orders that became `paid`                        | 23           | 51           | 36                        |
| orders that became `preparing`                   | 24           | 41           | 45                        |
| orders that became `delivered`                   | 18           | 45           | 42                        |
| p95 from placed to `preparing`                   | <= 2.5 s     | <= 2.5 s     | <= 2.5 s                  |
| menus from the cache                             | 326          | 644          | 481                       |
| the API's CPU, in processors                     | 0.21         | 0.12         | 0.14                      |
| the API's memory, highest                        | 280 MB       | 283 MB       | 272 MB                    |

(The numbers are of the old API. The new one is seen only in its own logs and in the queue.)

## The real cause, and the chain

1. The new pod cannot reach its database, so it is not ready and gets no HTTP requests. The old pods serve everybody.
2. The queue does not know about readiness. The new pod takes messages about finished steps, fails, and each one is hidden for 30 seconds.
3. The next try may land at the good pod, or again at the bad one. Who has bad luck five times becomes a dead letter.

## Diagnosis

**A good one says:** the new version has a wrong database host; the old version serves; the new pod takes part of the status messages, so
roll back now and do not wait; look into the dead letters of `status` afterwards.

**A tempting wrong one says:**

- "The database is down." The old pods use it without a problem.
- "Nothing is urgent, the new pod gets no traffic." No HTTP traffic, but messages.

## The fix

Revert the commit. Then check:

- The rollout is complete, and every pod is ready.
- `dishpatch_queue_messages{queue="status"}` is near 0, and so is `status-dlq`. Dead letters have to be sent back to the queue.

## What the system could do better

A consumer could stop taking messages while its own `/readyz` fails. It does not do that today: see the open question in the notes.

A **missing** variable is a different story: the process stops at once with exit code 1 and the line "Invalid settings: DISHPATCH_DB_HOST is
not set". Such a pod takes no messages.
