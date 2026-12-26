# Alert rules

`slo-rules.yaml` is made by Sloth out of [`catalog/slos.yaml`](../catalog/README.md). It has no alerts. The rest of this page is about `rules.yaml`.

`rules.yaml` is an ordinary Prometheus rule file. The platform can put its `groups` into a `PrometheusRule`. The limits fit the local stack
and are only a start: the platform measures its own.

Two requirements, both checked in every pull request by `scripts/check-alerts.py` (`scripts/compose-check.sh` runs it):

1. **A rule gives nothing away.** No rule, label or annotation refers to a switched-on failure: not to its name, not to the metric
   `dishpatch_faults_active`, not to the log lines about it. Those are the truth for the scoring, and the platform hides them from whoever
   investigates. A rule describes what really hurts: latency, errors, the age of a queue, the number of connections.
2. **A rule uses only names that exist and that a test holds.** Every metric and label must be in the metrics of the running services, and
   every metric and plain label value must be named in a test. Whoever renames one in the code breaks a test first; whoever changes the test too
   breaks this check. Otherwise a rule would fall silent, and a silent rule looks like a healthy system.

The label `service` says where the symptom was measured. It is not always where the cause is.

The rules expect `job` to be the service's name (`dishpatch-api`, ...), and the label `instance`. The `for` times are short, because a local incident lasts for
minutes only.
