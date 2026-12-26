# QueueMessagesOld

A message waits for more than 15 seconds before somebody takes it. The number is an estimate.

## Look at

- Is any reader alive and not paused?
- `dishpatch_message_duration_seconds` of the queue.

## Usual causes

- Every reader is busy, paused or gone.

## What to do

- See QueueBacklog.
