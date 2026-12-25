# Check questions

Questions for Szino about each phase. Try to answer first, then open the answer.

## A0 and the decisions before it

1. A1 has to add the required checks to the ruleset **before** auto-merge is turned on. Why?

<details>
<summary>Answer</summary>

Auto-merge waits for the requirements of the branch, not for the CI as such. If no check is required, nothing is
missing, and `gh pr merge --auto` merges at once, even while the CI is still running or red.

**The trap:** "auto-merge waits for the CI" is true only when the ruleset names the CI's jobs.

</details>

2. Then why does the ruleset not require the checks already in A0?

<details>
<summary>Answer</summary>

No workflow exists yet. A required check that never reports stays "expected" for ever, and nobody can bypass the
ruleset, so A0 could not be merged.

</details>

3. .NET 11 is newer than .NET 10. Why does the app stay on 10?

<details>
<summary>Answer</summary>

.NET 10 is the LTS release and the decision of the brief. .NET 11 is an STS release, and its support ends on the same
day, 2028-11-14. Moving would bring new features, but no longer support.

</details>

4. The Prometheus exporter is a beta. What keeps this risk small?

<details>
<summary>Answer</summary>

The code never calls the exporter: it records through .NET's `Meter` API. The version is pinned, and a test fixes the
metric names, so an update that renames something fails in CI and not on a dashboard.

</details>

5. Why should the setup SQL be tested as an administrator with only `CREATEROLE`?

<details>
<summary>Answer</summary>

That is what the master user is on RDS. A superuser skips the permission checks, so a script that works in a normal
test container can still fail there. For example, since PostgreSQL 16 the creator of a role cannot create a schema
owned by it without the `SET` option.

**The trap:** "it passed on a real PostgreSQL" proves little if the test connected as `postgres`.

</details>

6. Why does a worker not write an order's status directly into the database?

<details>
<summary>Answer</summary>

With one writer, the rules for status changes live in one place, and the workers' roles need no rights on the orders.
A faulty worker can damage only its own tables. The cost is one more step through the status queue.

</details>

## A1: the .NET skeleton

1. `/metrics` could be limited to port 8081 with `RequireHost("*:8081")`. Why is that not safe?

<details>
<summary>Answer</summary>

`RequireHost` compares the `Host` header, and the client writes that. A request to port 8080 with `Host: x:8081` would
pass. `Connection.LocalPort` is the port the connection really came in on.

**The trap:** the name sounds like a network rule, but it is a rule about a header.

</details>

2. Why does `/healthz` run no check at all?

<details>
<summary>Answer</summary>

Kubernetes restarts a pod whose liveness fails. If `/healthz` asked the database, a database outage would restart every
pod at once, and a restart does not repair a database. `/readyz` only takes the pod out of the traffic.

</details>

3. Tracing is off without an OTLP endpoint. Why do the log lines still have a `trace_id`?

<details>
<summary>Answer</summary>

ASP.NET Core itself starts an activity for each request when logging is on, and reads the caller's `traceparent`.
OpenTelemetry only records and exports those activities.

</details>

4. Why does the request log write `(unmatched)` for a 404, and not the path?

<details>
<summary>Answer</summary>

The path of a 404 is free text from anyone on the internet, and an AI reads the log later. As a metric label it would
also create a new time series for every address a scanner tries.

</details>

5. The exception handler clears the endpoint. What would the request log show without the extra line for it?

<details>
<summary>Answer</summary>

Every 500 would be `(unmatched)`: the route would be missing exactly where it is needed most.

</details>

6. `X-Forwarded-For` holds several addresses. Which one is `ip`?

<details>
<summary>Answer</summary>

The list is read from the right. Addresses in `DISHPATCH_TRUSTED_PROXIES` are skipped, and the first other address counts.
Which ranges are needed behind CloudFront is checked on the platform: with a VPC origin, the VPC's range is probably
enough.

**The trap:** taking the first address on the left would often "work", but a client can write that one freely.

</details>

7. ReadyToRun should make the start much quicker. Why did it gain so little here?

<details>
<summary>Answer</summary>

Most of the code that runs at the start is the framework, and the base image already has it compiled ahead of time. Only
our own assemblies and the packages are left.

</details>

## A2: the data model and the database

1. The administrator created `dishpatch_owner`. Why can it not simply create a schema for that role?

<details>
<summary>Answer</summary>

Since PostgreSQL 16 the creator of a role gets the `ADMIN` option on it, but not `SET`. `CREATE SCHEMA ... AUTHORIZATION x`
needs the right to become `x`. With `ADMIN` the administrator may give itself that right, and the script does.

**The trap:** as a superuser it works without that line, so a test with `postgres` finds nothing.

</details>

2. `setup.sql` is run again with a new password for `api`. What happens to the pods that are running?

<details>
<summary>Answer</summary>

Their open connections live on: a password is checked only at sign-in. New connections with the old password fail. So the
pods must get the new secret and restart soon after.

</details>

3. Why does `migrate` use another role than the API?

<details>
<summary>Answer</summary>

It must own the tables to change them. The API never gets the owner's password, so a hole in the API cannot drop a table
or give itself more rights.

</details>

4. The readiness check had a timeout of 2 seconds and still took 44. How?

<details>
<summary>Answer</summary>

The timeout only asked the query to stop. The driver then opened a second connection, to tell the server to cancel, and the
same hanging server did not answer that either.

**The trap:** a cancellation token is a request, not a limit. The limit is to stop waiting.

</details>

5. Why does a database that is refused quickly test less than one that hangs?

<details>
<summary>Answer</summary>

A refused connection is an error at once, and every code path ends quickly. A hanging one uses up timeouts, connections and
threads. That is why the test pauses the container instead of stopping it.

</details>

6. Why does an order line have no foreign key to the dish?

<details>
<summary>Answer</summary>

The line holds its own copy of the name and the price. An admin can delete or change the dish, and an old order stays as it
was.

</details>
