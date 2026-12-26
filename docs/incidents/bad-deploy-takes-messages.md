# A bad deploy that takes messages

**Level:** hard. The rollout looks harmless, and the symptom is far from it.

The system behaved like this until A10. Now it does so only with the fault.

## Trigger

- Fault: `{ "consumer.ignores-readiness": { "enabled": true } }` (the API's consumer does not care whether it is ready)
- And a commit changes `DISHPATCH_DB_HOST` of the API to a name that does not exist (`postgers`).
- Load: `steady`
- Locally: `scripts/incident.py consumer.ignores-readiness deploy:DISHPATCH_DB_HOST=postgers`

## Symptoms

- The rollout does not finish, as in [bad-deploy](bad-deploy.md), and the site works.
- **But some customers see the status of their order late**: it says "preparing" while the courier is at the door.
- Alerts that should fire: `DeploymentNotProgressing`, `StatusQueueGrowing`, later perhaps `DeadLettersPresent` for `status-dlq`.
- `dishpatch_message_wait_seconds` does **not** show it: it counts only the first try, and that one was quick.
- Logs of the **new** pod only: "Message ... (order.status) from the queue status failed, attempt 1", with "Name or service not known".

## Measured

|                                                  | before       | during                    | after                     |
| ------------------------------------------------ | ------------ | ------------------------- | ------------------------- |
| requests to the API, per second                  | 19.9         | 19.8                      | 20.0                      |
| failed requests                                  | 0            | 402: 1                    | 402: 3                    |
| p95 of `GET /api/restaurants/`                   | <= 0.01 s    | <= 0.01 s                 | <= 0.01 s                 |
| p95 of `GET /api/restaurants/{id:guid}/menu`     | <= 0.005 s   | <= 0.005 s                | <= 0.005 s                |
| p95 of `POST /api/orders/`                       | <= 0.5 s     | <= 0.25 s                 | <= 0.25 s                 |
| payment calls                                    | approved: 47 | approved: 96, declined: 1 | approved: 67, declined: 3 |
| messages in `status` / its dead letters, highest | 0 / 0        | 49 / 0                    | 36 / 0                    |
| p95 of a status message's wait in the queue      | <= 0.05 s    | <= 0.05 s                 | <= 0.05 s                 |
| orders that became `paid`                        | 24           | 48                        | 35                        |
| orders that became `preparing`                   | 25           | 38                        | 43                        |
| orders that became `delivered`                   | 22           | 46                        | 37                        |
| p95 from placed to `preparing`                   | <= 2.5 s     | <= 2.5 s                  | <= 2.5 s                  |

(The numbers are of the old API. The new one is seen only in its own logs and in the queue.)

## The real cause, and the chain

1. The new pod cannot reach its database. It is not ready, so it gets no HTTP requests.
2. The queue knows nothing about readiness. The new pod takes messages about finished steps, fails, and gives each one back with a wait of
   5 seconds, then 10, 20 and 40.
3. The next try may land at the good pod, or again at the bad one. Who has bad luck five times becomes a dead letter.

## Diagnosis

**A good one says:** the new version has a wrong database host; the new pod takes part of the status messages although it is not ready, so
roll back **now**; look into the dead letters of `status` afterwards.

**A tempting wrong one says:**

- "Nothing is urgent, the new pod gets no traffic." No HTTP traffic, but messages.
- "The couriers are slow." Their work is done; only the news about it is late.
- "The database is down." The old pods use it without a problem.

## The fix

Revert the commit. Then check:

- `dishpatch_queue_messages{queue="status"}` is near 0. Dead letters in `status-dlq` have to be sent back to the queue.
- In real life the second part is the lasting one: a consumer has to respect its own readiness.
