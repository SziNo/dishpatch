# A noisy neighbour

**Level:** hard. The guilty program has no metrics and no alert, and nothing is broken.

## Trigger

- No fault. The accounting's [sales report](../../apps/api/README.md#the-sales-report) starts while the shop is open, with 28 to 40 readers instead of 2. It reads the same database.
- The shop has a past: 100,000 to 130,000 orders. Without them the report has nothing to count.
- The database has two processors.
- Load: `steady`
- Locally: `scripts/incident.py report:30 --old-orders 120000 --alerts`

## Symptoms

- Ordering takes more than a second. Everything else is a little slower, and nothing fails.
- **Every** database span is slower, in all three services, also the simplest ones. No single query stands out.
- The API's processor use is not higher, and its connection pool is almost empty.
- The menus are as quick as before: they come from the cache.
- In the database, `pg_stat_activity` shows it at once: dozens of active connections of the role `dishpatch_report`. The dataset does not have this; whoever has access to the database can look.
- Nothing was deployed. The log has some lines of another service, `dishpatch-sales-report`: "Sales report started: ... 30 readers".

## Alerts

**1 alert from 1 service, 1 incident.**

| Alert            | Service         | How many | Where          | First after | Cause or symptom |
| ---------------- | --------------- | -------- | -------------- | ----------- | ---------------- |
| `ApiLatencyHigh` | `dishpatch-api` | 1        | `/api/orders/` | 80 s        | symptom          |

No alert is the cause: the job has none. The checkout is the first to cross the limit because it makes the most queries, one after the other.

## Measured

The database spans in the traces of one run of the dataset (`dataset/run.py --seed 1 noisy-neighbour`: 128,554 old orders, 30 readers, 1.07 times the visitors), median and p95 in milliseconds:

|                             | before    | during      | after     |
| --------------------------- | --------- | ----------- | --------- |
| `dishpatch-api`             | 0.4 / 1.9 | 5.8 / 187   | 0.4 / 3.1 |
| `dishpatch-kitchen-worker`  | 0.5 / 2.5 | 100 / 298   | 0.5 / 2.6 |
| `dishpatch-dispatch-worker` | 0.5 / 1.5 | 53 / 196    | 0.5 / 1.9 |
| a whole `POST /api/orders/` | 148 / 225 | 1303 / 1892 | 159 / 197 |

**Again in the closing run**, the same plan, now with the report's own database role: the same one alert, after 79 s.

|                             | before    | during      | after     |
| --------------------------- | --------- | ----------- | --------- |
| `dishpatch-api`             | 0.4 / 0.9 | 3.9 / 103   | 0.4 / 1.0 |
| `dishpatch-kitchen-worker`  | 0.4 / 2.2 | 96 / 387    | 0.4 / 2.6 |
| `dishpatch-dispatch-worker` | 0.4 / 1.0 | 8.9 / 196   | 0.4 / 1.1 |
| a whole `POST /api/orders/` | 129 / 187 | 1199 / 1603 | 130 / 246 |

The traces are a sample that prefers slow requests, so "during" looks a little worse than it was for everybody.

A short run (`report:20 --old-orders 90000 --seconds 20 60 20`): at most 3 of the API's 20 connections in use, its processor use 0.19 before and 0.13 during the report.

## The real cause, and the chain

1. Somebody starts the report by day, with 30 readers.
2. 30 queries at a time want the two processors of the database.
3. Each short query of the shop waits for its turn.
4. A checkout makes many of them one after the other, so its waits add up to more than a second.

## Diagnosis

**A good one says:** the job `dishpatch-sales-report` started just before the first slow request, and takes the database's processors. **Stop it**, and run it at night with few readers. In the format:
`resource_contention`, `stop_job`.

**A tempting wrong one says:**

- "The checkout is slow, so the API or the payment provider is the cause." The payment spans are as long as before; the database spans in all services are not.
- "A slow query, as in `slow-list-empty-pool`." There one query is slow. Here all of them are.
- "The API needs more copies." That would only bring more connections to a busy database.
- "The database is too small." It is large enough for the shop; look at what changed.

## The fix

Stop the job: the spans are short again within seconds. Later: a time table, 2 readers, a read replica, or a limit of connections for its role (`ALTER ROLE dishpatch_report CONNECTION LIMIT 2`). The limit is not set on purpose: with it there would be no incident.
