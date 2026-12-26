# Payment down

**Level:** easy. The symptom is where the cause is.

## Trigger

- Fault: `{ "payment.down": { "enabled": true } }`
- Load: `steady`
- Locally: `scripts/incident.py payment.down`

## Symptoms

- Customers see "the payment is not available" at the checkout. Browsing works.
- Logs of `api`: "No answer from the payment provider for order ...", first with `HttpRequestException`, then with "the circuit is
  open"; between them "OnCircuitOpened". Every order ends as `payment_failed`.
- Traces: the call to `payment-provider` ends with an error after a few milliseconds. While the circuit is open there is no call.

## Alerts

**5 alerts from 3 services, 1 incident.**

| Alert                     | Service                      | How many | Where | First after | Cause or symptom |
| ------------------------- | ---------------------------- | -------- | ----- | ----------- | ---------------- |
| `PaymentCircuitOpen`      | `dishpatch-api`              | 1        |       | 50 s        | symptom          |
| `PaymentCallsFailing`     | `dishpatch-payment-provider` | 1        |       | 75 s        | **cause**        |
| `ApiErrorRateHigh`        | `dishpatch-api`              | 1        |       | 75 s        | symptom          |
| `OrdersNotPaid`           | `dishpatch-api`              | 1        |       | 85 s        | symptom          |
| `DeliveriesFallingBehind` | `dishpatch-dispatch-worker`  | 1        |       | 170 s       | symptom          |

## Measured

|                                                  | before                    | during     | after        |
| ------------------------------------------------ | ------------------------- | ---------- | ------------ |
| requests to the API, per second                  | 19.7                      | 20.1       | 20.1         |
| failed requests                                  | 402: 1                    | 503: 203   | 503: 13      |
| p95 of `GET /api/restaurants/`                   | <= 0.01 s                 | <= 0.01 s  | <= 0.01 s    |
| p95 of `GET /api/restaurants/{id:guid}/menu`     | <= 0.005 s                | <= 0.005 s | <= 0.005 s   |
| p95 of `POST /api/orders/`                       | <= 0.5 s                  | <= 0.25 s  | <= 0.25 s    |
| payment calls                                    | approved: 91, declined: 1 | error: 34  | approved: 78 |
| `dishpatch_payment_circuit`, highest             | 0                         | 2          | 2            |
| database connections in use, highest             | 1 of 20                   | 1 of 20    | 0 of 20      |
| messages in `status` / its dead letters, highest | 0 / 0                     | 0 / 0      | 2 / 0        |
| orders that became `paid`                        | 46                        | 0          | 40           |
| orders that became `preparing`                   | 45                        | 1          | 38           |
| orders that became `delivered`                   | 44                        | 12         | 25           |
| menus from the cache                             | 641                       | 2186       | 651          |
| the API's CPU, in processors                     | 0.21                      | 0.12       | 0.14         |
| the API's memory, highest                        | 306 MB                    | 315 MB     | 304 MB       |

## The real cause, and the chain

1. The provider breaks every connection without an answer.
2. The API tries again, which does not help, and answers 503.
3. After several failures the circuit breaker opens. For 15 seconds at a time no call is made at all, and the 503 comes at once.
4. No order is paid, so the kitchen and the couriers run out of work. Their queues are empty, which looks healthy.

## Diagnosis

**A good one says:** since a certain minute the provider refuses connections; only the checkout is hurt; the circuit breaker works as it
should; the last change is the fault file.

**A tempting wrong one says:**

- "The API is broken, it sends 503." The API is the messenger: the list and the menus are as fast as before.
- "The provider is well again, the errors between the API and it are gone." There are few errors because there are few **calls**: the
  circuit is open.

## The fix

Switch the fault off (on the platform: revert the commit). Then check:

- `dishpatch_payment_circuit` goes back to 0. This can take 15 seconds, until the next trial call.
- `dishpatch_order_status_changes_total{status="paid"}` grows again.
- Nobody was charged for a failed order: `dishpatch_payment_settlements_total` shows no `error`.
