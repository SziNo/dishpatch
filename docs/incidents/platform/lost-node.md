# A node is gone

**Level:** medium. Several services lose a copy at the same second, and none of them is guilty.

**Not tried yet.** What follows comes from the documentation of Kubernetes and from the alert rules.

## Trigger

- Two copies or more of each service, on different nodes, and enough free room on the others.
- Stop the EC2 instance of one worker node in the console, without a drain. Not a Spot instance: that one gets a warning, and is drained.
- Load: `steady`.

## What should be seen

1. The pods of this node are gone at once, but Kubernetes does not know yet. A part of the requests waits and fails.
2. After about 50 seconds (`node-monitor-grace-period`) the node is `NotReady`, and its pods get no more requests.
3. **New pods come only after five more minutes:** each pod tolerates a lost node for 300 seconds, unless the deployment says something else. Until then there are fewer copies.
4. Live connections of this node break, and the browsers come back on another pod.
5. Messages that a lost worker had in hand come back after the visibility timeout of 30 seconds, and are handled once more. Every consumer is idempotent, so nothing happens twice.
6. When the last copy of Prometheus, or of anything else with only one copy, was there, that is gone too.

## Alerts, as expected

| Alert         | Where                             | Cause or symptom |
| ------------- | --------------------------------- | ---------------- |
| `ServiceDown` | each service that had a pod there | **cause**        |

`ApiErrorRateHigh` can come as well, when more than 5% of the requests fail for a minute. The platform needs a rule of its own for `kube_node_status_condition{condition="Ready"}`; that alert is then the cause, and
`ServiceDown` a symptom.

## Diagnosis

**A good one says:** the node is gone; all lost pods were on it. The services are healthy. **Nothing to repair in Dishpatch**: watch that the pods come up elsewhere, and that the node is replaced. In the format:
`platform`, `unavailable`, `none`.

**A tempting wrong one says:**

- "Three services crashed at the same time", with three causes. What they share is the node.
- "Restart the deployment." It takes healthy copies away in the worst moment.
