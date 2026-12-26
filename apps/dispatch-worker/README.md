# dishpatch-dispatch-worker

The simulated couriers. A ready order gets the courier with the fewest open deliveries, and the delivery goes through `picked_up`,
`on_the_way` and `delivered`. The settings, logs, metrics and health checks come from
[`Dishpatch.Shared`](../shared/README.md), the messages from [`Dishpatch.Messaging`](../shared/README.md#messages), the database
settings from [`db/`](../db/README.md).

It has the management port (8081) only, and writes only its own schema, `dispatch`. The couriers are part of the demo data
(`seed-demo`); without them every message fails and ends in the dead-letter queue.

| Message        | Queue               | Meaning                   |
| -------------- | ------------------- | ------------------------- |
| `order.ready`  | from `dispatch`     | a courier can take it     |
| `order.status` | to `status` (`api`) | the delivery's new status |

## Settings

| Variable                     | Default | Meaning                                            |
| ---------------------------- | ------- | -------------------------------------------------- |
| `DISHPATCH_SIMULATION_SPEED` | `1`     | 1 to 1000; at 10 the couriers are ten times faster |

It needs the URLs of the queues `dispatch` and `status`.

At speed 1 the pick-up takes about 8 seconds, the start 2, and the ride 20 to 60, which depends on the courier; each up to 20 % shorter
or longer.

## Readiness

`/readyz` needs the database and the dispatch queue. While it fails, the worker takes no messages.

## Test

From `apps/`:

```bash
dotnet test --project dispatch-worker/tests/Dishpatch.DispatchWorker.Tests
scripts/build-images.sh && scripts/smoke-test.sh dishpatch-dispatch-worker:local dishpatch-dispatch-worker
```
