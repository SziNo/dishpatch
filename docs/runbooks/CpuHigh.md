# CpuHigh

A process uses more than one processor.

## Look at

- Did the traffic grow as well (`http_server_request_duration_seconds_count`)?
- Seconds of CPU for one request: the CPU rate divided by the request rate. Has it changed?

## Usual causes

- More visitors.
- A change that needs more CPU for each request.

## What to do

- More visitors: more pods.
- More for each request: find the change. More pods only pay for it.
