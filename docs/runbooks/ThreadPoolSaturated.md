# ThreadPoolSaturated

Work waits for a thread. Every route gets slow, also those that do almost nothing.

## Look at

- The CPU: low with many threads means that the threads are blocked, not busy.
- Traces: a long time in the API without any span inside.

## Usual causes

- Code that blocks a thread while it waits.
- Much more traffic than before.

## What to do

- A change that blocks: take it back. A bigger pod does not help, because nothing is computing.
