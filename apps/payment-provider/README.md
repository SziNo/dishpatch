# dishpatch-payment-provider

A simulated payment service. It plays a third party: the other services know only its HTTP interface. The settings, logs,
metrics and health checks come from [`Dishpatch.Shared`](../shared/README.md).

It remembers nothing and has no dependency, so `/readyz` is 200 as long as the process answers, and any number of copies can
run. It does not check who calls: only `api` should be able to reach it.

## Endpoints

| Endpoint                                                   | Body                                     | Answer                                                                    |
| ---------------------------------------------------------- | ---------------------------------------- | ------------------------------------------------------------------------- |
| `POST /v1/authorizations` with an `Idempotency-Key` (UUID) | `{"amountCents": 1250, "card": "valid"}` | 201 with the `id`; 402 with the `code` `declined` or `insufficient_funds` |
| `POST /v1/authorizations/{id}/capture`                     | `{"amountCents": 1250}`                  | 200                                                                       |
| `POST /v1/authorizations/{id}/refund`                      | `{"amountCents": 1250}`                  | 200                                                                       |

`card` is a test card: `valid`, `declined` or `insufficient_funds`. There is no field for a card number. The same key always gets the
same `id`.

## Settings

| Variable                       | Default | Meaning                                                                      |
| ------------------------------ | ------- | ---------------------------------------------------------------------------- |
| `DISHPATCH_PAYMENT_LATENCY_MS` | `120`   | the median time of an answer; about one in a hundred takes 2.5 times as long |

## Test

From `apps/`:

```bash
dotnet test --project payment-provider/tests/Dishpatch.PaymentProvider.Tests
scripts/build-images.sh && scripts/smoke-test.sh dishpatch-payment-provider:local dishpatch-payment-provider
```
