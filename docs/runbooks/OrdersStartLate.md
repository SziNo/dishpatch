# OrdersStartLate

Customers have paid, and the kitchen begins late.

## Look at

- `dishpatch_queue_messages{queue="kitchen"}` and the age of its oldest message.
- `dishpatch_message_duration_seconds{queue="kitchen"}`: does one message take long, or are there too many?
- `dishpatch_outbox_oldest_age_seconds` of the API: did the message leave at all?

## Usual causes

- The kitchen worker is slow, paused or gone.
- Messages that come back again and again.
- The staff of a restaurant do not accept their orders.

## What to do

- More workers help when there are many quick messages, not when each one is slow.
- The number is of finished waits: after the repair it stays high until the waiting orders are through.
