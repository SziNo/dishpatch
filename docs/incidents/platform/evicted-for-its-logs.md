# Evicted for its own logs

**Level:** hard. A pod disappears again and again, and it did nothing wrong in memory or processor.

**Not tried yet**, apart from the amount of the logs.

## Trigger

- Deploy the API with `resources.limits.ephemeral-storage: 8Mi`. It looks reasonable: the root filesystem is read-only, and nobody writes to `/tmp`.
- Load: `steady`, for an hour.

## What should be seen

- **The log files of a container count as its ephemeral storage**, although the container writes only to standard output.
- With `steady` one local copy of the API wrote 12,277 lines and 4.8 MB in about eight minutes: 10 kB per second, 35 MiB in an hour. Two pods share this, so each one reaches 8 MiB after **about 25 minutes**.
- The kubelet then evicts the pod: the event `Evicted`, "exceeds its local ephemeral storage limit". The old pod stays in the list as `Failed`, and a new one starts.
- The more traffic, the sooner. It looks like an effect of the load.
- Nothing in the application's log, apart from an ordinary shutdown. The workers log ten times less, so with the same limit they would live for hours.

## Alerts, as expected

**None of ours.** The new pod has a new name, so `ProcessRestarted` sees nothing, and the second copy goes on. The platform needs a rule for `kube_pod_status_reason{reason="Evicted"}`; that alert is then the cause.

## Diagnosis

**A good one says:** the pods are evicted since the deploy that added a limit of 8 MiB, and the logs alone fill it. **Roll back**, or set the limit above what the kubelet keeps of the logs (`containerLogMaxSize` times
`containerLogMaxFiles`), or set none. In the format: `dishpatch-api`, `bad_configuration`, `rollback` or `fix_configuration`.

**A tempting wrong one says:**

- "A memory leak", because the pods are replaced after a regular time. An eviction for storage is not an `OOMKilled`.
- "Too much traffic, so more copies." It takes longer then, and does not go away.
- "It was not the deploy: it was fine for 25 minutes."

## To check on the platform

- That the kubelet of this node type measures ephemeral storage, and its `containerLogMaxSize`. If it is below the limit, old files are compressed or deleted first, and the eviction may never come.
