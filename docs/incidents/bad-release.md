# A bad release

**Level:** medium. The deploy is the cause this time, and the trace shows why.

## Trigger

- No fault. The API is replaced by release `0.2.0` ([what is wrong with it](../../apps/releases/README.md)): the restaurant list shows the most popular dish of each restaurant, and asks the database once for
  every dish.
- The shop has a past: about 70,000 orders. Without them the same release is quick.
- Load: `steady`
- Locally: `scripts/build-release.sh 0.2.0`, then `scripts/incident.py release:0.2.0 --old-orders 70000 --alerts`

## Symptoms

- Right after the rollout the restaurant list takes many seconds, up to a minute. After a minute the cart and the checkout are slow too.
- `dishpatch_build_info` has a new `version` and `commit`, and the same `configuration`. The log has "Started: version 0.2.0".
- Traces of `GET /api/restaurants/`: about 100 database spans in one request, one after the other. Each takes some milliseconds, and almost all have the same text.
- There are few errors. The new version is not broken, it is slow.

## Alerts

**9 alerts from 2 services, 1 incident.**

| Alert                     | Service                     | How many | Where                                                                                  | First after | Cause or symptom |
| ------------------------- | --------------------------- | -------- | -------------------------------------------------------------------------------------- | ----------- | ---------------- |
| `ProcessRestarted`        | `dishpatch-api`             | 1        |                                                                                        | 10 s        | symptom          |
| `DatabasePoolExhausted`   | `dishpatch-api`             | 1        |                                                                                        | 75 s        | symptom          |
| `ApiLatencyHigh`          | `dishpatch-api`             | 4        | `/api/cart/`, `/api/cart/items/{dishId:guid}`, `/api/orders/`, `/api/orders/{id:guid}` | 115 s       | symptom          |
| `ApiLatencyHigh`          | `dishpatch-api`             | 1        | `/api/restaurants/`                                                                    | 120 s       | **cause**        |
| `DeliveriesFallingBehind` | `dishpatch-dispatch-worker` | 1        |                                                                                        | 155 s       | symptom          |
| `MemoryHigh`              | `dishpatch-api`             | 1        |                                                                                        | 275 s       | symptom          |

`ProcessRestarted` is the deploy itself: here the new version has the address of the old one. On the platform a new pod has its own address, and this alert should not come.

## Measured

A short run with `--old-orders 70000 --seconds 20 60 20`:

|                                              | before     | during    | after      |
| -------------------------------------------- | ---------- | --------- | ---------- |
| requests to the API, per second              | 19.9       | 2.5       | 19.0       |
| p95 of `GET /api/restaurants/`               | <= 0.005 s | > 10 s    | <= 0.005 s |
| p95 of `GET /api/restaurants/{id:guid}/menu` | <= 0.005 s | <= 0.75 s | <= 0.005 s |
| p95 of `POST /api/orders/`                   | <= 0.5 s   | <= 5 s    | <= 0.5 s   |
| database connections in use, highest         | 1 of 20    | 20 of 20  | 0 of 20    |
| the API's CPU, in processors                 | 0.24       | 0.37      | 0.53       |

The alerts are from one run of the dataset (`dataset/run.py --seed 1 bad-release`: 86,896 old orders, 1.14 times the visitors).

## The real cause, and the chain

1. Release `0.2.0` makes about 100 queries for one restaurant list, and each one reads the whole table of order lines.
2. The database has two processors here, and they are busy with these queries.
3. Each list holds a connection for many seconds, so the pool is empty.
4. Everything that needs the database waits for a connection: the cart, the checkout, the readiness check.

## Diagnosis

**A good one says:** release `0.2.0` of the API is the cause: its restaurant list makes one query for each dish. **Roll back**; then repair it with one grouped query, and an index if it is still needed.

**A tempting wrong one says:**

- "The database is slow", or "it needs an index": each query is quick. Their number is the problem, and it is new since the release.
- "The pool is too small." A larger one would send still more queries to a busy database.
- "It is like `slow-list-empty-pool`." The alerts are, but there one single query is slow, and nothing was deployed.

## The fix

Go back to `0.1.0`. The tables did not change, so this is safe. Check that the p95 of the list is below 10 milliseconds again.
