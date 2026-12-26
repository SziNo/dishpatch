# DatabasePoolExhausted

Almost every connection of one process is in use. New work waits, and gets an error after some seconds.

## Look at

- Is there a long query? `pg_stat_activity`: `state`, `query`, `now() - query_start`, for the `application_name` of the service.
- Connections that are `idle` in the database but "used" in the pool were taken and not given back.
- Does the number follow the traffic, or does it only grow?

## Usual causes

- A slow query holds each connection for longer.
- Code that does not return its connections.
- More traffic than the pool was made for.

## What to do

- Slow query: repair or stop it.
- A leak: a restart gives the connections back for some time; then find the change that brought it.
- A bigger pool is the last choice: the database has a limit too.
