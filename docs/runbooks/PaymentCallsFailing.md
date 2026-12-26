# PaymentCallsFailing

More than 10% of the calls to the payment provider fail or time out.

## Look at

- `dishpatch_payment_attempts_total` by `result`: `error` is an answer with a 5xx or no connection, `timeout` is no answer in time.
- A trace of `POST /api/orders/`: how long did each try take?
- Is the provider itself well (`up`, its own logs)?

## Usual causes

- The provider is down or overloaded.
- A network change between the API and the provider.

## What to do

- Nothing to repair in the API. Tell the provider.
- No customer pays twice: a second try of the same checkout has the same key.
