# DeliveriesFallingBehind

Less than half as many orders are delivered as were paid.

## Look at

- Where do the orders stop? `dishpatch_order_status_changes_total` by `status`: find the first status whose rate falls.
- The queue in front of that step, and the worker behind it.

## Usual causes

- The worker of the step where they stop.
- The status messages do not arrive at the API: then the work is done, and only the news is missing (`dishpatch_queue_messages{queue="status"}`).

## What to do

- Repair the first step that stands still. The later ones are only empty.
