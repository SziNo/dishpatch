# ApiErrorRateHigh

More than 5% of the requests to one route end with a 5xx. Customers see an error.

## Look at

- Which routes? One route points at what only that route needs; many routes point at something shared: the database, the pool.
- Logs of `dishpatch-api` with `status` 500 and above; the line before it with the same `trace_id` has the exception.
- A 503 with the code `payment_unavailable` on `POST /api/orders/` is the payment provider, not the API.
- `/readyz` of each pod, and `db_client_connection_count` against `db_client_connection_max`.

## Usual causes

- The payment provider is away: see PaymentCallsFailing and PaymentCircuitOpen.
- No free database connection: see DatabasePoolExhausted.
- A new version with a mistake.

## What to do

- If it began with a deploy or a change of the configuration, take that back first.
- Otherwise go to the runbook of the dependency that fails.
