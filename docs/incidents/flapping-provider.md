# A provider that comes and goes

**Level:** medium. When somebody looks, it may just work.

## Trigger

- Fault: `{ "payment.errors": { "enabled": true, "periodSeconds": 336 } }` (for the first half of each period every answer is an error, in the second half everything works)
- Load: `steady`
- Locally: `scripts/incident.py payment.errors:'{"periodSeconds":300}' --alerts --seconds 90 740 90`

## Symptoms

- Nobody can pay for some minutes, then everybody can, then nobody again.
- The alerts fire, are resolved, and fire again.
- Logs of `api`: "No answer from the payment provider", then "the circuit is open". Between them long quiet parts.

## Alerts

**14 alerts from 3 services, 1 incident.**

| Alert                     | Service                      | How many | Where          | First after | Cause or symptom |
| ------------------------- | ---------------------------- | -------- | -------------- | ----------- | ---------------- |
| `PaymentCircuitOpen`      | `dishpatch-api`              | 3        |                | 40 s        | symptom          |
| `ApiErrorRateHigh`        | `dishpatch-api`              | 3        | `/api/orders/` | 70 s        | symptom          |
| `OrdersNotPaid`           | `dishpatch-api`              | 3        |                | 80 s        | symptom          |
| `PaymentCallsFailing`     | `dishpatch-payment-provider` | 3        |                | 130 s       | **cause**        |
| `DeliveriesFallingBehind` | `dishpatch-dispatch-worker`  | 2        |                | 160 s       | symptom          |

## Measured

One run of the dataset (`dataset/run.py --seed 1 flapping-provider`):

- three rounds of failures, each a little less than three minutes long, with as long quiet parts between them
- four or five different alerts fired in each round, and stopped again: 14 in all
- the first alert of a round came about 40 seconds after its beginning

## The real cause, and the chain

1. The provider answers each payment with an error for some minutes.
2. The circuit breaker of the API opens, and closes again when the provider is well.
3. The rules look back two minutes, so an alert goes on for a while after the provider is well again.

## Diagnosis

**A good one says:** **one** incident: the provider fails again and again, in a regular rhythm. The next round will come, also when all is quiet at the moment.

**A tempting wrong one says:**

- "It is over." Look at the last ten minutes, not at the last one.
- "Three incidents." They have the same cause and the same alerts.
- "The API opens its circuit without a reason." It protects itself, and the provider's errors come first.

## The fix

Switch the fault off; in real life: tell the provider, with the times of the rounds. Check that no error comes for longer than a whole period.
