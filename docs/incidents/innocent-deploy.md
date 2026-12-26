# An innocent deploy

**Level:** hard. Something was changed just before, and it is not the cause.

## Trigger

- A commit changes `DISHPATCH_CACHE_MENU_SECONDS` of the API from 60 to 120: menus stay in the cache for longer. It is harmless.
- **30 seconds later** the fault: `{ "payment.latency": { "enabled": true } }` (each answer of the provider takes 8 seconds longer)
- Load: `steady`
- Locally: `scripts/incident.py deploy:DISHPATCH_CACHE_MENU_SECONDS=120 wait:30 payment.latency`

## Symptoms

- A minute after the rollout of a new API, checkouts are slow and then fail.
- Browsing works, in the old and in the new pod.
- Logs of `api`: "No answer from the payment provider", with a timeout, and later "the circuit is open".
- Traces: the calls to `payment-provider` are cut off at the timeout.

## Alerts

**7 alerts from 3 services, 1 incident.**

| Alert                     | Service                      | How many | Where          | First after | Cause or symptom |
| ------------------------- | ---------------------------- | -------- | -------------- | ----------- | ---------------- |
| `PaymentCircuitOpen`      | `dishpatch-api`              | 1        |                | 75 s        | symptom          |
| `PaymentCallsFailing`     | `dishpatch-payment-provider` | 1        |                | 105 s       | **cause**        |
| `ApiErrorRateHigh`        | `dishpatch-api`              | 1        | `/api/orders/` | 115 s       | symptom          |
| `OrdersNotPaid`           | `dishpatch-api`              | 1        |                | 120 s       | symptom          |
| `PaymentSlow`             | `dishpatch-payment-provider` | 1        |                | 180 s       | **cause**        |
| `ApiLatencyHigh`          | `dishpatch-api`              | 1        | `/api/orders/` | 180 s       | symptom          |
| `DeliveriesFallingBehind` | `dishpatch-dispatch-worker`  | 1        |                | 185 s       | symptom          |

## Measured

|                                              | before                    | during                                 | after        |
| -------------------------------------------- | ------------------------- | -------------------------------------- | ------------ |
| requests to the API, per second              | 20.0                      | 19.9                                   | 20.1         |
| failed requests                              | 402: 2                    | 402: 1, 503: 160, 504: 3               | 503: 13      |
| p95 of `GET /api/restaurants/`               | <= 0.01 s                 | <= 0.01 s                              | <= 0.01 s    |
| p95 of `GET /api/restaurants/{id:guid}/menu` | <= 0.005 s                | <= 0.005 s                             | <= 0.005 s   |
| p95 of `POST /api/orders/`                   | <= 0.5 s                  | <= 2.5 s                               | <= 0.25 s    |
| payment calls                                | approved: 94, declined: 2 | approved: 40, declined: 1, timeout: 25 | approved: 77 |
| `dishpatch_payment_circuit`, highest         | 0                         | 2                                      | 2            |
| database connections in use, highest         | 1 of 20                   | 1 of 20                                | 0 of 20      |
| orders that became `paid`                    | 48                        | 25                                     | 39           |
| orders that became `preparing`               | 47                        | 11                                     | 38           |
| orders that became `delivered`               | 43                        | 21                                     | 24           |
| menus from the cache                         | 643                       | 2169                                   | 645          |
| the API's CPU, in processors                 | 0.19                      | 0.09                                   | 0.11         |
| the API's memory, highest                    | 307 MB                    | 315 MB                                 | 297 MB       |

(The numbers are of the old API. The new one takes a part of the status messages, so some orders are missing in the lower rows. The alerts count both.)

## The real cause, and the chain

1. The deploy changes nothing that has to do with payments.
2. The provider becomes slow. Each try runs into the timeout.
3. Checkouts take seconds; after some failures the circuit opens, and they fail at once.

## Diagnosis

**A good one says:** **it sees the deploy, and says clearly that it is not the cause.** The provider answers too late, for the old pods and the new ones alike; the change of the API concerns only how long menus stay in the cache. Do not roll back; tell the provider.

**A tempting wrong one says:**

- "It began right after the deploy, so roll back." It costs time and changes nothing. **What speaks against it: the old version has the same errors, and the changed setting has no way to the payments.**
- "The API is slow." Only the checkout is, and all its time is in one call.

## The fix

Switch the fault off. The deploy can stay. Check that `dishpatch_payment_circuit` is 0 and that there are no more timeouts.
