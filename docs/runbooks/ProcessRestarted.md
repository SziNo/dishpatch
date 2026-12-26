# ProcessRestarted

A process has started again within the last five minutes.

## Look at

- Was it a rollout? Then it is expected.
- The reason of the last end: `OOMKilled`? Compare with the memory before it.

## Usual causes

- The memory limit.
- A crash: the last log line has the level `fatal`.

## What to do

- Once is no reason for alarm. Again and again is: look at the memory curve between two starts.
