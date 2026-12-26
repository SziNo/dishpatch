# Two faults at the same time

**Level:** hard. Two independent causes, and one hides behind the other.

## Trigger

- Faults: `{ "payment.errors": { "enabled": true, "share": 0.5 }, "dispatch.stuck": { "enabled": true } }`
- Load: `steady`
- Locally: `scripts/incident.py payment.errors:'{"share":0.5}' dispatch.stuck`

## Symptoms

- Many payments fail. That is loud.
- And no order is delivered. That is quiet, and easy to explain away: fewer payments, fewer deliveries.

## Alerts

**5 alerts from 3 services, 2 incidents.**

| Alert                     | Service                      | How many | Where          | First after | Cause or symptom |
| ------------------------- | ---------------------------- | -------- | -------------- | ----------- | ---------------- |
| `PaymentCircuitOpen`      | `dishpatch-api`              | 1        |                | 60 s        | symptom          |
| `PaymentCallsFailing`     | `dishpatch-payment-provider` | 1        |                | 80 s        | **cause**        |
| `ApiErrorRateHigh`        | `dishpatch-api`              | 1        | `/api/orders/` | 95 s        | symptom          |
| `OrdersNotPaid`           | `dishpatch-api`              | 1        |                | 105 s       | symptom          |
| `DeliveriesFallingBehind` | `dishpatch-dispatch-worker`  | 1        |                | 140 s       | **cause**        |

## Measured

|                                                  | before                    | during                  | after                     |
| ------------------------------------------------ | ------------------------- | ----------------------- | ------------------------- |
| requests to the API, per second                  | 19.6                      | 19.9                    | 19.7                      |
| failed requests                                  | 402: 1                    | 503: 164                | 402: 1, 503: 12           |
| p95 of `GET /api/restaurants/`                   | <= 0.01 s                 | <= 0.01 s               | <= 0.01 s                 |
| p95 of `GET /api/restaurants/{id:guid}/menu`     | <= 0.005 s                | <= 0.005 s              | <= 0.005 s                |
| p95 of `POST /api/orders/`                       | <= 0.5 s                  | <= 0.5 s                | <= 0.25 s                 |
| payment calls                                    | approved: 88, declined: 1 | approved: 48, error: 54 | approved: 74, declined: 1 |
| `dishpatch_payment_circuit`, highest             | 0                         | 2                       | 2                         |
| database connections in use, highest             | 1 of 20                   | 1 of 20                 | 0 of 20                   |
| messages in `status` / its dead letters, highest | 2 / 0                     | 1 / 0                   | 4 / 0                     |
| orders that became `paid`                        | 44                        | 26                      | 37                        |
| orders that became `preparing`                   | 44                        | 27                      | 34                        |
| orders that became `delivered`                   | 42                        | 0                       | 60                        |
| menus from the cache                             | 640                       | 2165                    | 640                       |
| the API's CPU, in processors                     | 0.17                      | 0.09                    | 0.11                      |
| the API's memory, highest                        | 306 MB                    | 309 MB                  | 294 MB                    |

## The real cause, and the chain

1. **First:** half of the provider's answers are errors. The retries are not enough, the circuit opens, checkouts end with a 503.
2. **Second, independent of it:** couriers on the way never arrive.
3. The alerts are the ones of [payment-down](payment-down.md), the same five. Only the numbers differ: with a dead provider the deliveries **fell**, here there are **none** at all, while 27 orders were cooked.

## Diagnosis

**A good one says:** **it finds two independent causes.** The provider answers with errors; and since the same minute no courier arrives, not even with orders that were paid before. The payments cannot explain the second one.

**A tempting wrong one says:**

- "One incident: no payments, so no deliveries." The paid orders are not delivered either.
- After the payments are repaired: "Solved." `DeliveriesFallingBehind` would go on.

## The fix

Switch both faults off. Check both ends separately: payments without `error`, and deliveries as many as payments.
