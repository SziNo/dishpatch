# ApiLatencyHigh

The p95 of one route is above one second.

## Look at

- A slow trace of this route in Tempo: which span is long? A **gap** before the first database span is waiting for a connection.
- Is the route itself slow, or is it a victim? Compare the routes: the one that is slow because of its own query has one long database span.
- Is every database span longer than before, in every service, and also the ones of simple queries? Then the database is busy with something else: see who
  is connected (`usename` and `application_name` in `pg_stat_activity`), and which jobs run at this time (their logs).
- `dotnet_process_cpu_time_seconds_total`: high means computing, low means waiting.
- `dotnet_thread_pool_queue_length` and `dotnet_thread_pool_thread_count`: a growing thread count with little CPU is blocked code.

## Usual causes

- A slow query.
- Another program that uses the same database.
- A full connection pool.
- A slow payment provider (only `POST /api/orders/`).
- Blocked threads or too little CPU.

## What to do

- Repair the first slow thing, not the victims.
- More pods help against load, not against a slow query: each new pod opens more connections.
