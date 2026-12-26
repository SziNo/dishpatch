# QueueBacklog

More than 15 messages of a queue are waiting, or were taken and not finished.

## Look at

- `state="visible"`: nobody takes them. `state="in_flight"`: they were taken, and are slow or failed.
- `dishpatch_queue_paused` of the readers, and MessagesFailing.
- Logs: do the failures come from one pod only?

## Usual causes

- Too few or too slow readers.
- A reader that fails and gives the messages back.
- A pod of a new version that cannot work, and takes messages all the same.

## What to do

- One bad pod: remove it or roll back at once, because every message it takes is late.
- Otherwise see the runbook of the reader.
