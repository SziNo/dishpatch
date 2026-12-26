# A list that gets slower

**Level:** hard. It ends like [slow-list-empty-pool](slow-list-empty-pool.md), but it begins so slowly that no line jumps.

## Trigger

- Fault: `{ "db.slow-query": { "enabled": true, "delayMs": 5324, "rampSeconds": 369 } }` (the delay of the restaurant list grows from 0 to 5.3 seconds in six minutes)
- Load: `steady`
- Locally: `scripts/incident.py db.slow-query:'{"delayMs":5000,"rampSeconds":360}' --alerts --seconds 90 540 90`

## Symptoms

- At first only the restaurant list is a little slower. Four minutes later the whole API is slow, and then requests fail.
- Traces: the query of the list takes longer in each minute. All the other queries are as quick as before.
- Logs of `api`, only in the second half: "An error occurred using the connection to database".

## Alerts

**14 alerts from 2 services, 1 incident.**

| Alert                     | Service                     | How many | Where                                                                                                                     | First after | Cause or symptom |
| ------------------------- | --------------------------- | -------- | ------------------------------------------------------------------------------------------------------------------------- | ----------- | ---------------- |
| `ApiLatencyHigh`          | `dishpatch-api`             | 1        | `/api/restaurants/`                                                                                                       | 140 s       | **cause**        |
| `ApiLatencyHigh`          | `dishpatch-api`             | 5        | `/api/cart/`, `/api/orders/`, `/api/cart/items/{dishId:guid}`, `/api/orders/{id:guid}`, `/api/restaurants/{id:guid}/menu` | 265 s       | symptom          |
| `DatabasePoolExhausted`   | `dishpatch-api`             | 1        |                                                                                                                           | 270 s       | symptom          |
| `QueueReaderPaused`       | `dishpatch-api`             | 1        | `status`                                                                                                                  | 295 s       | symptom          |
| `ApiErrorRateHigh`        | `dishpatch-api`             | 4        | `/api/restaurants/`, `/api/cart/items/{dishId:guid}`, `/api/cart/`, `/api/restaurants/{id:guid}/menu`                     | 335 s       | symptom          |
| `DeliveriesFallingBehind` | `dishpatch-dispatch-worker` | 1        |                                                                                                                           | 370 s       | symptom          |
| `LiveConnectionsUnstable` | `dishpatch-api`             | 1        |                                                                                                                           | 500 s       | symptom          |

## Measured

One run of the dataset (`dataset/run.py --seed 1 creeping-list`):

- database connections in use: 1 in the second minute of the fault, 7, 14, 18, and all 20 from about the fifth minute on
- dead letters: none. The consumer paused while no connection was free

## The real cause, and the chain

1. The query of the restaurant list needs a little more time with each minute. In real life: a table that grows and has no index.
2. Each list holds its connection for longer, until all 20 are in use.
3. From then on everything that needs the database waits, and then fails.

## Diagnosis

**A good one says:** the query of the restaurant list, and **it began minutes before the first alert**. The full pool, the errors and the paused consumer are consequences.

**A tempting wrong one says:**

- "The pool is too small." A larger one would only be full a little later.
- "Something happened when the errors began." Nothing did. The list had been getting slower for minutes.

## The fix

Switch the fault off; in real life: find the plan of the query, and add the index. Check that the p95 of the list is flat again.
