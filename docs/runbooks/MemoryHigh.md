# MemoryHigh

A process uses more than 400 MB.

## Look at

- The curve: a step after more traffic, or a line that only goes up?
- `dotnet_gc_last_collection_heap_size_bytes`: does the heap grow after each collection?

## Usual causes

- A leak.
- A limit that is too small for the traffic.

## What to do

- A leak ends with `OOMKilled`. A restart at a quiet moment gains time; then find the change.
