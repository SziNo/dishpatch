# QueueReaderPaused

A process takes no messages, because it is not ready or because a dependency does not answer. This protects the messages.

## Look at

- `/readyz` of that pod names the check that fails.
- If the pod is ready: the log line "A dependency does not answer", with the exception. A full connection pool does not always make a pod unready.
- Is it one pod or all of them?

## Usual causes

- A dependency is away or has no room (the database, its connection pool, the queue).
- A new version with a wrong setting: then it is only the new pod.

## What to do

- One new pod: roll back, without a hurry.
- All pods: repair the dependency. The messages wait, and nothing is lost.
