# PaymentSlow

A customer waits more than two seconds for the payment.

## Look at

- `http_client_request_duration_seconds` for the provider: is one call slow, or are there several tries?
- `dishpatch_payment_attempts_total{result="timeout"}`.

## Usual causes

- The provider is slow.
- A part of its answers is lost, and the retries take the time.

## What to do

- Tell the provider. The timeout and the number of retries are settings (`DISHPATCH_PAYMENT_*`): a shorter timeout frees the customers sooner, but more payments fail.
