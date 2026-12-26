# dishpatch-kitchen-worker

The simulated kitchens. It takes the paid orders from the queue, and moves each one through `accepted`, `preparing` and
`ready`. The settings, logs, metrics and health checks come from [`Dishpatch.Shared`](../shared/README.md), the messages from
[`Dishpatch.Messaging`](../shared/README.md#messages), the database settings from [`db/`](../db/README.md).

It has the management port (8081) only. It writes only its own schema, `kitchen`: the orders belong to `api`, which hears about
every step through the status queue.

| Message           | Queue               | Meaning                                     |
| ----------------- | ------------------- | ------------------------------------------- |
| `order.paid`      | from `kitchen`      | a new ticket                                |
| `kitchen.command` | from `kitchen`      | the staff accept, reject or finish an order |
| `order.status`    | to `status` (`api`) | the ticket's new status                     |
| `order.ready`     | to `dispatch`       | a courier can come                          |

The simulation does what nobody did on the order board. When somebody watched the board in the two minutes before the payment, it
gives them more time (120 seconds, see the settings) for "accept" and for "ready", and then goes on by itself.

## Settings

| Variable                       | Default | Meaning                                                                 |
| ------------------------------ | ------- | ----------------------------------------------------------------------- |
| `DISHPATCH_SIMULATION_SPEED`   | `1`     | 1 to 1000; at 10 the kitchen is ten times faster                        |
| `DISHPATCH_STAFF_WAIT_SECONDS` | `120`   | 0 to 3600: how much longer it waits for the staff; the speed counts too |

It needs the URLs of all three queues.

At speed 1 a ticket waits about 3 seconds, starts about 2 seconds later, and takes the preparation time of its restaurant, each
up to 20 % shorter or longer.

## Readiness

`/readyz` needs the database and the kitchen queue. No request ever goes to a worker, but this stops a rollout with wrong
settings, and while it fails the worker takes no messages.

## Test

From `apps/`:

```bash
dotnet test --project kitchen-worker/tests/Dishpatch.KitchenWorker.Tests
dotnet test --project tests/Dishpatch.Flow.Tests      # all the services together
scripts/build-images.sh && scripts/smoke-test.sh dishpatch-kitchen-worker:local dishpatch-kitchen-worker
```
