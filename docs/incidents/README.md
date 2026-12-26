# The incident catalog

Failures on purpose, each with its real cause: with these the platform's AI is tested. The files tell the answer, so the AI must not
read this folder while it is tested.

| Scenario                                                  | Level   | Switched by                                 | What people notice                          |
| --------------------------------------------------------- | ------- | ------------------------------------------- | ------------------------------------------- |
| [payment-down](payment-down.md)                           | easy    | `payment.down`                              | nobody can pay                              |
| [bad-deploy](bad-deploy.md)                               | easy    | a wrong environment variable                | nothing: the rollout does not finish        |
| [slow-kitchen](slow-kitchen.md)                           | medium  | `kitchen.slow`                              | paid orders do not move                     |
| [poisoned-dish](poisoned-dish.md)                         | medium  | `kitchen.poison`                            | a few orders never move, all the others do  |
| [bad-deploy-takes-messages](bad-deploy-takes-messages.md) | hard    | the same, with `consumer.ignores-readiness` | some orders show an old status              |
| [slow-list-empty-pool](slow-list-empty-pool.md)           | hard    | `db.slow-query`                             | everything is slow, also what is not broken |
| [busy-but-healthy](busy-but-healthy.md)                   | control | the profiles `rush` and `spike`, no fault   | nothing: there are only more visitors       |

More come in phase A11.

## How the numbers were measured

On one developer machine, with the local stack and the profile `steady`:

```bash
cd apps && scripts/build-images.sh
scripts/incident.py payment.down          # each file has its own command
docker compose down --volumes             # when finished
```

The script reads `/metrics` of every service every five seconds: 30 seconds before the fault, 60 seconds with it (one scenario needs
longer), 45 seconds after it. "Highest" is the highest of these looks, so a short peak between two looks can be missed. The p95 is the
end of a histogram bucket. The numbers show the **shape** of an incident; on the platform they will be others.

The simulation runs at five times the normal speed, see `apps/loadgen/README.md`.

## Alerts

The alerts live in the platform's repository. The names here are proposals, so that a scenario can say what should fire.
