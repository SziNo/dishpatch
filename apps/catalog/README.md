# The service catalog and the SLOs

For programs, and for whoever is on call.

- **`services.json`**: every service with its owner, what it does, whom it calls (over HTTP or through a queue) and what happens **without** that one, what else it uses, its
  SLOs and its alerts. `runbooks` says where the runbook of an alert is. The owners are invented teams.
- **`slos.yaml`**: the objectives, in the format of [Sloth](https://sloth.dev). `scripts/slo-rules.sh` makes [`alerts/slo-rules.yaml`](../alerts/slo-rules.yaml) out of it.

| Service                      | SLO                        | Goal in 30 days | Good means                                               |
| ---------------------------- | -------------------------- | --------------- | -------------------------------------------------------- |
| `dishpatch-api`              | `requests-succeed`         | 99.5%           | not a 5xx                                                |
|                              | `requests-fast`            | 99%             | answered within one second                               |
|                              | `orders-can-be-placed`     | 99.5%           | a checkout without a 5xx                                 |
|                              | `orders-delivered-in-time` | 90%             | delivered within three minutes, at simulation speed 1    |
|                              | `live-updates-fresh`       | 99%             | a change reaches the open pages within two seconds       |
|                              | `messages-fresh`           | 99%             | a message is taken from the queue within five seconds    |
| `dishpatch-payment-provider` | `payments-fast`            | 95%             | an approved payment within one second, seen from the API |
| `dishpatch-kitchen-worker`   | `messages-fresh`           | 99%             | a message is taken from the queue within five seconds    |
| `dishpatch-dispatch-worker`  | `messages-fresh`           | 99%             | a message is taken from the queue within five seconds    |

`dishpatch-sales-report` is a job (`kind`): a command of the API's image, without an SLO, metrics or alerts.

**There are no burn rate alerts.** The incident catalog says which alerts belong to each incident, and more alerts would change that. The platform switches them on by removing `disable`.

On Kubernetes, Sloth's operator reads the same content as a `PrometheusServiceLevel`: each document of `slos.yaml` without `version` is the `spec`.

What keeps this true: the CI compares the list with `compose.yaml`, the queues, the alert rules and the runbooks. `scripts/compose-check.sh` looks for every metric of an SLO in the running
services. `scripts/observability-check.sh` compares the calls with the trace of a real order.
