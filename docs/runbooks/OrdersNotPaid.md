# OrdersNotPaid

More than 20% of the new orders end as `payment_failed`.

## Look at

- Are the payments failing (PaymentCallsFailing), or are the cards declined (`result="declined"`)?

## Usual causes

- The payment provider.
- Many declined cards: perhaps somebody tries stolen ones.

## What to do

- Provider: see PaymentCallsFailing.
- Declined cards: look at the number of orders for each customer and at the client addresses.
