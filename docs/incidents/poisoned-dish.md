# A poisoned dish

**Level:** medium. The average is perfect, and some customers wait forever.

## Trigger

- Fault: `{ "kitchen.poison": { "enabled": true, "dishId": "4992d0d1-7215-8690-80dc-919688f1bd75" } }` (the "Ham Sandwich" of the "Example
  Corner Deli" in the demo data)
- Load: `steady`, with `DISHPATCH_LOAD_FAVOURITE_DISH` set to the same id: one order in five is for this dish
- Locally:

  ```bash
  dish=4992d0d1-7215-8690-80dc-919688f1bd75
  scripts/incident.py kitchen.poison:"{\"dishId\":\"$dish\"}" --dish $dish
  ```

  The fault needs three minutes here: a message becomes a dead letter after five tries, and the waits between them are 5, 10, 20
  and 40 seconds.

## Symptoms

- A few customers complain that their order stays "paid". All the others are served as fast as ever.
- Logs of `kitchen-worker`: "Message ... (order.paid) from the queue kitchen failed, attempt 1", then 2, up to 5, with the exception "No recipe for the
  dish ...".
- Traces: the kitchen's span of such an order ends with an error, again and again.

## Alerts

**3 alerts from 1 service, 1 incident.**

| Alert                | Service                    | How many | Where     | First after | Cause or symptom |
| -------------------- | -------------------------- | -------- | --------- | ----------- | ---------------- |
| `MessagesFailing`    | `dishpatch-kitchen-worker` | 1        | `kitchen` | 90 s        | **cause**        |
| `QueueBacklog`       | `dishpatch-kitchen-worker` | 1        |           | 140 s       | symptom          |
| `DeadLettersPresent` | `dishpatch-kitchen-worker` | 1        |           | 180 s       | symptom          |

## Measured

|                                                    | before       | during                     | after                      |
| -------------------------------------------------- | ------------ | -------------------------- | -------------------------- |
| requests to the API, per second                    | 19.6         | 20.0                       | 19.7                       |
| failed requests                                    | 0            | 402: 6                     | 402: 1                     |
| p95 of `GET /api/restaurants/`                     | <= 0.01 s    | <= 0.01 s                  | <= 0.025 s                 |
| p95 of `GET /api/restaurants/{id:guid}/menu`       | <= 0.005 s   | <= 0.005 s                 | <= 0.005 s                 |
| p95 of `POST /api/orders/`                         | <= 0.25 s    | <= 0.25 s                  | <= 0.5 s                   |
| payment calls                                      | approved: 95 | approved: 281, declined: 6 | approved: 102, declined: 1 |
| database connections in use, highest               | 1 of 20      | 0 of 20                    | 0 of 20                    |
| messages in `kitchen` / its dead letters, highest  | 0 / 0        | 29 / 10                    | 24 / 21                    |
| messages in `dispatch` / its dead letters, highest | 1 / 0        | 0 / 0                      | 0 / 0                      |
| messages in `status` / its dead letters, highest   | 2 / 0        | 0 / 0                      | 0 / 0                      |
| orders that became `paid`                          | 47           | 159                        | 45                         |
| orders that became `preparing`                     | 48           | 122                        | 58                         |
| orders that became `delivered`                     | 43           | 123                        | 55                         |
| p95 from placed to `preparing`                     | <= 2.5 s     | <= 2.5 s                   | <= 90 s                    |
| menus from the cache                               | 640          | 2146                       | 640                        |
| the API's CPU, in processors                       | 0.21         | 0.16                       | 0.17                       |
| the API's memory, highest                          | 305 MB       | 309 MB                     | 292 MB                     |

## The real cause, and the chain

1. The kitchen's code fails for one dish, always.
2. The message comes back after 5 seconds, then 10, 20 and 40, and fails each time. After the fifth time it goes to the dead letters.
3. The customer has paid, and nobody will ever cook. The API does not know: for it the order is "paid".

## Diagnosis

**A good one says:** all the failed orders have the same dish; the others are fine; so it is the message's content, not the kitchen's health;
these customers have paid, so the dead letters have to be sent back after the fix.

**A tempting wrong one says:**

- "The kitchen is broken, start it again." The same messages fail again.
- "It is over, the errors stopped." They stopped because the messages are in the dead letters now.

## The fix

Switch the fault off; in real life: repair the code. **Then send the dead letters back to the queue.** Without that the customers who paid
never get anything. Then check:

- `dishpatch_queue_messages{queue="kitchen-dlq"}` is 0.
- The orders that were stuck are "preparing" now. Those with tries left get there by themselves, late: the p95 goes up **after** the fix.
