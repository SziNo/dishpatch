# PaymentCircuitOpen

Too many payments failed, so the API does not call the provider for 15 seconds at a time. Every checkout gets a 503 at once.

## Look at

- When did PaymentCallsFailing begin? The circuit is a consequence.
- The number of failing calls falls now, because there are no calls. That is not a recovery.

## Usual causes

- The provider is down, too slow, or answers with errors.

## What to do

- Nothing to do at the circuit: it tries one call every 15 seconds and closes by itself when that works.
