# QueueReaderPaused

A process is not ready, so it takes no messages. This protects the messages.

## Look at

- `/readyz` of that pod names the check that fails.
- Is it one pod or all of them?

## Usual causes

- A dependency is away (the database, the queue).
- A new version with a wrong setting: then it is only the new pod.

## What to do

- One new pod: roll back, without a hurry.
- All pods: repair the dependency. The messages wait, and nothing is lost.
