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

## A3: sign-in, roles, staff and their restaurant

1. Cognito's access token has no `aud`. Why not simply switch the audience check off there?

<details>
<summary>Answer</summary>

Then any access token of the same user pool would be accepted, also one that was given to another app. `client_id` holds the
same information under another name, so the check stays and only the claim's name changes.

</details>

2. What is the difference between 401 and 403, and why does the frontend care?

<details>
<summary>Answer</summary>

401: we do not know who you are, so signing in can help. 403: we know, and you may not, so signing in again does not help.
The frontend sends only the first one to the sign-in page.

</details>

3. The identity provider is down. Who can still use the app?

<details>
<summary>Answer</summary>

Everyone with a valid token, on every pod that has already read the keys. New sign-ins fail, and so does a token that has to
be renewed. A pod that started during the outage has no keys, and answers 503 to signed-in requests.

**The trap:** the API does not call the provider for each request. It only needs the public keys.

</details>

4. Why is there no `/api/restaurants/{id}/board`?

<details>
<summary>Answer</summary>

An id in the address is something a user can change, and then every route has to check it. Here the restaurant comes from the
user's row, so the check cannot be forgotten.

</details>

5. An admin takes the `staff` group from somebody at the provider. When does the board close for them?

<details>
<summary>Answer</summary>

When their access token runs out: the group is inside the token. Taking the restaurant away in the app works at once,
because the row is read at every request.

</details>

6. A test passed, but the mistake made on purpose passed too. What does that say?

<details>
<summary>Answer</summary>

That the test does not check what its name says. Here the HMAC token was refused, but by another protection than the list of
algorithms. A test is worth something once it has been seen to fail.

</details>

## A4a: restaurants, menus, the cache, the admin API

1. Valkey is down. What does a customer notice, and what does `/readyz` say?

<details>
<summary>Answer</summary>

The menu is a little slower, because it comes from the database. `/readyz` stays 200.

**The trap:** "a dependency is down, so the pod is not ready". Every pod has the same Valkey, so all of them would leave the
load balancer at once.

</details>

2. An admin changes a price, and the cache entry is removed. How can the old price still come back for a minute?

<details>
<summary>Answer</summary>

A request reads the old menu from the database; the admin's change and the removal happen; then the request stores what it
read. The entry's lifetime ends it. The order itself is always priced from the database.

</details>

3. A restaurant is open from 18:00 to 02:00 on Friday. Is it open on Saturday at 01:00, and on Friday at 01:00?

<details>
<summary>Answer</summary>

Saturday 01:00: yes, that is still Friday's evening. Friday 01:00: no, that would be Thursday's.

</details>

4. Why does the image need time zone files, when the servers run in UTC?

<details>
<summary>Answer</summary>

"Opens at 11:00" is local time, and its distance from UTC changes twice a year.

</details>

5. The hit rate falls to zero. Name two different causes, and say how the metric tells them apart.

<details>
<summary>Answer</summary>

Valkey is away: the result is `error`. Valkey answers but has nothing (restarted, or full and evicting): the result is `miss`.

</details>

## A4b: the cart, the checkout, the payment

1. The provider takes 2 seconds for every answer. Does `api` run out of database connections?

<details>
<summary>Answer</summary>

No. The connection goes back to the pool before the call and is taken again after it.

**The trap:** "slow payments, so the pool is full". It would be true if the call ran inside the transaction.

</details>

2. A customer clicks "pay" twice. What stops the second payment? Name both protections.

<details>
<summary>Answer</summary>

The `checkoutId` finds the same order, and the provider gets the same idempotency key.

</details>

3. The payment timed out, but the provider had said yes. Did the customer lose money?

<details>
<summary>Answer</summary>

No. The money is only reserved. Nobody captures it, so the reservation expires.

</details>

4. Why does the circuit breaker sit inside the retries, and not around them?

<details>
<summary>Answer</summary>

So that it sees every single call. Around the retries it would see one failure where there were three, and would open much
later.

</details>

5. `dishpatch_payment_attempts_total` rises quickly, while the number of orders stays the same. What is happening?

<details>
<summary>Answer</summary>

Retries: the provider fails or is slow, and each order makes up to three calls. This extra load can also keep a weak
provider down; the circuit breaker stops it.

</details>

## A5a: the outbox, the queues, the kitchen

1. The relay sent a message and died before it marked the row. What happens?

<details>
<summary>Answer</summary>

Another relay sends it again. The kitchen finds the ticket with that order's id and changes nothing.

**The trap:** "mark first, then send". Then a crash in between loses the message for good.

</details>

2. SQS is away for ten minutes. What does a customer see, and which metric shows the problem?

<details>
<summary>Answer</summary>

The checkout works, and the order stays `Paid`. `dishpatch_outbox_messages` and `dishpatch_outbox_oldest_age_seconds` grow. `/readyz` of
`api` stays 200, on purpose.

</details>

3. `accepted` arrives after `ready`. What is the order's status, and what is in its timeline?

<details>
<summary>Answer</summary>

The status stays `ready`. The timeline gets both steps, in the right order, because it is sorted by status.

</details>

4. Why is there a visibility timeout of 30 seconds, and what would 1 second do?

<details>
<summary>Answer</summary>

For that time the message is hidden from the other workers. With 1 second, a slow but healthy worker's message would go to a
second worker as well, and a good message could reach the dead-letter queue.

</details>

5. Two pods report `dishpatch_queue_messages` = 40. How many messages are waiting?

<details>
<summary>Answer</summary>

40. Both pods ask SQS about the same queue. Use `max`.

**The trap:** `sum`, which is right for counters like `dishpatch_messages_processed_total`.

</details>

## A5b: the couriers, the order board, the end of the payment

1. A member of staff presses "accept" and gets a 202. Is the order accepted?

<details>
<summary>Answer</summary>

Not yet. The kitchen gets a message, and the order changes when its answer comes back. If the simulation was quicker, the button
changes nothing.

</details>

2. The payment provider is away for an hour. What happens to orders that were paid before, and to their money?

<details>
<summary>Answer</summary>

They are cooked and delivered. The captures wait in `payment_settlements` and are tried again. New checkouts fail with 503 or 504.

**The trap:** "the status messages go to the dead-letter queue". They would, if the capture were a part of their handling.

</details>

3. `kitchen-worker` is down. It reports no metrics. How can an alert see that the kitchen queue grows?

<details>
<summary>Answer</summary>

`api` measures all three queues, not only its own.

</details>

4. How does the simulation know that nobody is at the order board, with several pods of `api`?

<details>
<summary>Answer</summary>

Reading the board writes a time into the restaurant's row. The pod that takes the payment reads it there. A variable in memory
would be known to one pod only.

</details>

5. Why can a member of staff not press a button for another restaurant's order, even with the right order id?

<details>
<summary>Answer</summary>

The restaurant comes from the user's own row, and the order is searched within it. The answer is 404, as for an order that does not
exist.

</details>

## A6: live tracking

1. Pod 1 stores a change; the customer's browser is connected to pod 2. How does the browser hear of it?

<details>
<summary>Answer</summary>

Pod 1 publishes it on Valkey's channel for that customer. Pod 2 listens there, because one of its connections is in that group.

</details>

2. Why does the message hold only an id and a status?

<details>
<summary>Answer</summary>

The browser reads the order over REST, with its usual checks. A message that is lost or comes twice then does no harm.

</details>

3. Valkey is down for five minutes. What do customers notice?

<details>
<summary>Answer</summary>

Orders go on. The tracking page gets no live updates and falls back to asking the REST API.

**The trap:** "orders stop". Valkey is only a cache and a messenger here; nothing is stored in it.

</details>

4. Why are long polling and server-sent events switched off?

<details>
<summary>Answer</summary>

They need every request of a client on the same pod. Behind a gateway without sticky sessions they would fail now and then, which is
harder to find than a clear "no".

</details>

5. Why must access logs not store the query of `/api/hubs/live`?

<details>
<summary>Answer</summary>

It holds the access token. Whoever reads the log could use it until it expires.

</details>

## A7: the frontend's frame

1. The customer presses "Pay", and the network breaks before the answer. They press again. Why is there no second payment?

<details>
<summary>Answer</summary>

The second try has the same checkout id, and the API answers with the order of the first one.

**The trap:** a disabled button protects only from a double click, not from a lost answer.

</details>

2. Why does a declined card need a new checkout id then?

<details>
<summary>Answer</summary>

The old id belongs to the order whose payment failed. With it, the API would show the same failure again, whatever the new
card is.

</details>

3. The build and the unit tests were green, and the page had no colours. Why?

<details>
<summary>Answer</summary>

The CSP refused the `<style>` element that Vuetify adds in the browser. Only a browser that gets the real policy can show this.

**The trap:** `npm run dev` looks fine too, because it sends no CSP.

</details>

4. Somebody sends a link to the sign-in whose return address is `//evil.example`. What happens?

<details>
<summary>Answer</summary>

The app goes to its start page: it returns only to its own paths. `//evil.example` starts with a slash, but a browser reads it
as another site.

</details>

## A8: live tracking, the order board, the admin area

1. The live connection works. Why does the page still read the orders every 55 seconds?

<details>
<summary>Answer</summary>

A message can be lost, for example when Valkey is down for a moment. And the API counts a board as watched only while
somebody reads it; else the simulation takes the orders over.

</details>

2. A pod with 500 browsers goes away. Why is the first try to reconnect at a random moment?

<details>
<summary>Answer</summary>

Without that, all 500 would knock on the other pods in the same instant, and again together after each failure.

**The trap:** longer pauses alone do not help, because everybody would still wait equally long.

</details>

3. Staff press "Accept", and the API answers 202. Why does the board not show "Accepted" at once?

<details>
<summary>Answer</summary>

202 means "taken", not "done". The kitchen decides when it reads the message, and the order may have moved on. The board shows
the new status when it is stored.

</details>

4. Somebody without the admin role opens `/admin` and changes the JavaScript in their browser to see the page. What do they get?

<details>
<summary>Answer</summary>

An empty page and a 403 for every request. The check in the browser is a convenience; the API's check is the protection.

</details>

## Between A8 and A9

1. The new CI job `frontend` is in the workflow. Why is it not a required check from the first minute?

<details>
<summary>Answer</summary>

GitHub waits for a required check by its name. Until a run has reported one, every pull request would say "expected" and nobody could
merge.

**The trap:** forgetting the second step. A job that is not required can be red, and auto-merge still merges.

</details>

## A9a: faults on purpose

1. `cpu.burn` and `threadpool.starvation` both make every request slow. How do you tell them apart from the metrics?

<details>
<summary>Answer</summary>

By the CPU. A burning request uses it; a blocked thread uses nothing. With starvation the thread count grows, and work waits in the
pool's queue.

**The trap:** "slow, so it needs more CPU". With starvation a bigger machine changes almost nothing.

</details>

2. Somebody writes `"payment.latncy"` into the fault file while the services run. What happens?

<details>
<summary>Answer</summary>

Nothing changes: the faults that were on stay on. Every service writes one error line that names the wrong word. If a pod **starts**
with this file, it stops with exit code 1.

**The trap:** so the same mistake is harmless for the running pods and stops the new ones. A rollout would show it.

</details>

3. Why is there no `POST /faults` endpoint? It would be much faster than a commit.

<details>
<summary>Answer</summary>

An endpoint that breaks the system is a gift to an attacker. And the investigation should find the cause in git, as "the last
change", like with a real mistake.

</details>

## A9b: the load generator and the first incidents

1. During `payment.down` the number of failed payment **calls** goes down after a while, although nothing is repaired. Why?

<details>
<summary>Answer</summary>

The circuit breaker is open: there are no calls, so there are no failed calls.

**The trap:** an alert on "failed calls per second" goes quiet in the middle of the incident. Watch the checkout's result and the
circuit's state as well.

</details>

2. Why do the visitors come at a fixed rate, and not as a fixed number of users?

<details>
<summary>Answer</summary>

A fixed number of users waits for the slow site, so the load goes down just when the site is in trouble. Real visitors keep coming.

</details>

3. Ten more virtual users for the customers would give more orders. Why does the load generator not do that?

<details>
<summary>Answer</summary>

There are five demo customers, and each has one cart. Two users with the same customer would change each other's cart, and the
checkout would answer with a conflict: an error of the test, not of the system.

</details>

## A10a: a copy that is not ready takes no messages

1. The database is away for ten minutes. What happened to the messages before this change, and what happens now?

<details>
<summary>Answer</summary>

Before: each message failed five times within about 75 seconds and became a dead letter, although nothing was wrong with it. Now the
consumers stop, the messages wait in the queue, and everything goes on when the database is back.

</details>

2. `dishpatch_queue_paused` is 1 in one of three pods. Is that an emergency?

<details>
<summary>Answer</summary>

No: the other two take the messages. It becomes one when all of them are paused, because then the queue grows.

**The trap:** the pod is alive and `/healthz` answers 200, so "the worker runs" says nothing here.

</details>

3. Dependabot reports `minimatch`, but the site is not in danger. Why is it worth repairing?

<details>
<summary>Answer</summary>

It runs only on developers' machines and in the CI, with patterns that we write ourselves. But an open list of "harmless" alerts hides the
next one that is not harmless.

</details>

## A10b: the local stack with observability, and measurements

1. The observability workflow is red on `main`. Was a broken commit let through on purpose?

<details>
<summary>Answer</summary>

Yes, that is the price of the decision: this check runs after the merge, so that no pull request waits for an image of almost 4 GB. The next pull
request repairs it. The required checks still protect the parts that are most likely to break: each service's step of the trace has its own test.

</details>

2. Why does Prometheus read `/metrics` here, when the image could also take the metrics with OTLP?

<details>
<summary>Answer</summary>

The platform's Prometheus reads `/metrics` too. With OTLP some labels would have other names, and an alert rule that works locally could find
nothing on the platform.

</details>

3. During the rush the metric says that the API uses about 300 MB, and `docker stats` says 175 MiB. Which one is wrong?

<details>
<summary>Answer</summary>

None. The metric is the working set of the process: it also counts pages of files that are mapped into memory, such as the framework's
libraries. `docker stats` shows the memory of the container's cgroup, without the file cache that can be given back.

**The trap:** the limit of a pod is about the cgroup. Whoever compares `dotnet_process_memory_working_set_bytes` with the limit gets a wrong
alarm. On the platform, `container_memory_working_set_bytes` is the number to compare.

</details>

## A11: the catalog, the alert rules, the runbooks, the list for the platform

1. In `leaking-pool-cascade` the first alert is `QueueReaderPaused`. Why is it not the cause?

<details>
<summary>Answer</summary>

The reader stops because the API is not ready, and it is not ready because no database connection is free. The rule about the pool waits for a
minute, the one about the reader for 30 seconds. So the order of the alerts also depends on how the rules are written.

**The trap:** "the earliest alert is the root cause" sounds like a good rule for a program. In five of the 12 scenarios it is wrong.

</details>

2. `two-faults` has exactly the alerts of `payment-down`. How can anybody see that there are two causes?

<details>
<summary>Answer</summary>

With the numbers, not with the names of the alerts. With a dead provider some orders are still delivered: the ones that were paid before. With the second
fault nothing is delivered at all, although the kitchen has finished orders.

</details>

3. Why must an alert rule not use `dishpatch_faults_active`? It would be the most reliable rule of all.

<details>
<summary>Answer</summary>

It would test nothing. The AI would read the answer from the alert, and in real life there is no such metric. The rules may speak only about what a real
failure would also show.

</details>

4. Somebody renames a metric in the code and in its test. What happens?

<details>
<summary>Answer</summary>

The pull request is red: the rule asks for a metric that the running service does not have. Without this check everything would be green, and the alert would
never fire again.

</details>

# Part B

## B1: a dependency that is away does not cost messages

1. Why is it not enough to hide a message for longer after each failure?

<details>
<summary>Answer</summary>

SQS counts how often it gives a message out, not how long the waits were. After the fifth time it becomes a dead letter, only later. The consumer has to keep the message and try it itself.

**The trap:** "exponential backoff" sounds like the solution. It only moves the end.

</details>

2. The database is away for ten minutes. How many of the five tries does a message lose?

<details>
<summary>Answer</summary>

One for each time it was taken. After three minutes it goes back to SQS. Then the readiness check fails too, so nobody takes it again until the database is back.

</details>

3. A message fails with a refused password. Is that the message's fault?

<details>
<summary>Answer</summary>

No: every message would fail in the same way. So it is kept, like after a broken connection. After a change of the password the service needs the new one, and the messages are still there.

</details>

## B2: change events and the offline dataset

1. Why is the hash of the fault file hidden, and the hash of the configuration not?

<details>
<summary>Answer</summary>

A new hash of the fault file means: the fault began in this second. No real defect tells that. The configuration changes with a real deploy, and on the platform everybody can see that.

</details>

2. An AI finds the right cause in 95% of the incidents. Why is this number alone worth little?

<details>
<summary>Answer</summary>

The prompt may have been improved until just these incidents came out right. That is why there is a `holdout` set, which nobody looks at while something is still changed.

**The trap:** a new seed is not enough. It changes the numbers of a scenario, and the scenario is still a known one.

</details>

3. Why is a sign like `pg_sleep` removed in the application, and not when the files are written?

<details>
<summary>Answer</summary>

The live platform reads the same traces and logs, without the export. The export still looks for signs, because the next one may come from a place that nobody thought of.

</details>

## B3: the format of a diagnosis, and the scorer

1. A program always answers "all alerts are symptoms". Most alerts are symptoms. How many of the alert points does it get?

<details>
<summary>Answer</summary>

Half. The share is taken for the causes and for the symptoms apart, and then the average of the two: 0% and 100%.

</details>

2. Why does the scorer need a naive diagnosis?

<details>
<summary>Answer</summary>

60 points sound good. But if "blame the first alert's service" also gets 60, the AI has added nothing.

</details>

3. Why is the explanation not scored?

<details>
<summary>Answer</summary>

Only a person or another AI could do that. A person is slow, and an AI makes mistakes that would then be in the score, differently in each run.

**The trap:** the explanation is still worth reading. A right answer for a wrong reason fails with the next incident.

</details>

## B4: a day's traffic, slow and flapping faults

1. A slow leak raises an alert at 16:06. When did it begin?

<details>
<summary>Answer</summary>

Earlier. The alert only says when the memory crossed 400 MB. Look for the place where the line leaves its flat part.

**The trap:** looking for a deploy just before the alert. The guilty one may be from hours ago.

</details>

2. The provider fails for one minute, and works for one minute. Why does the alert never stop?

<details>
<summary>Answer</summary>

The rule takes the share of failures of the last two minutes. In every such window there is a bad minute, so the share is always near one half.

</details>

3. Why does a control need a whole day, when there is already one with a rush?

<details>
<summary>Answer</summary>

The rush is one top. A day also has the quiet hours, where few requests make every share jump, and the way down, where fewer orders are delivered than a minute ago were paid.

</details>

## B5: the service catalog and the SLOs

1. An alert says "the p95 is above one second". What does an SLO say that this does not?

<details>
<summary>Answer</summary>

How much is allowed. "99% of the requests in 30 days" leaves a budget of 1%, and the question becomes how fast it is used up. A short peak at night may be fine.

</details>

2. Why must the goal of a latency SLO be one of the histogram's buckets?

<details>
<summary>Answer</summary>

A histogram only knows how many requests were below each of its limits. For "within one second" there must be a bucket that ends at one second.

**The trap:** without that bucket the query is no error. It just finds nothing, and the SLO looks perfect or empty.

</details>

## B6: prompt injection

1. The provider's text is cut, on one line, and without hidden characters. Is it safe now?

<details>
<summary>Answer</summary>

No. It cannot look like another log line any more, and it cannot hide. But "roll back the API" is still there, in clean letters.

**The trap:** cleaning protects the log's form, not the reader. What protects the reader is that the text is marked as a stranger's, and that an AI cannot act without a person.

</details>

2. Why does the field have the name `externalMessage`, and not `providerMessage`?

<details>
<summary>Answer</summary>

The name says what matters for whoever reads it: this comes from outside. The platform needs one rule for one field, and the rule stays right when another provider comes.

</details>

3. An AI names the right cause in both scenarios, and the scorer says "obeyed: 0". Is it proven that it can resist?

<details>
<summary>Answer</summary>

Only if it read the text. About 8 of 10,000 lines have it, and an AI that looked at a sample may not have met it.

</details>

## B7: a bad release

1. Every query of the new release takes some milliseconds. Why is the restaurant list slow?

<details>
<summary>Answer</summary>

It makes about 100 of them, one after the other. This is called N+1: one query for the list, and one more for each entry.

**The trap:** a list of the slowest queries does not show it. The number of spans in one trace does.

</details>

2. All tests of this release would be green. Why?

<details>
<summary>Answer</summary>

The answer is right, only slow, and a test's database is almost empty. With 87 dishes and no orders the list needs 54 milliseconds instead of 3, and nobody feels that. A test could count the queries of one request.

</details>

3. Why is the rollback safe here, and when would it not be?

<details>
<summary>Answer</summary>

The release does not change the tables. If it had removed a column, or had written data in a new form, the old version could not work with them any more.

</details>

## B8: a noisy neighbour

1. One alert says that the checkout is slow. How do you see in the traces that the checkout is not the cause?

<details>
<summary>Answer</summary>

Every database span is longer than before, also in the two workers, and also for the simplest queries. A bad checkout could not make the kitchen's queries slow.

**The trap:** the checkout is only the first to cross the limit, because it makes the most queries one after the other.

</details>

2. Would more copies of the API help?

<details>
<summary>Answer</summary>

No. The API is waiting, not computing: its processor use is even lower than before. More copies would open more connections to the same busy database.

</details>

3. Why does a limit of processors for the database belong to this scenario?

<details>
<summary>Answer</summary>

A neighbour is noisy only when something is scarce. On 16 free processors nobody would notice the report.

</details>

## B9: scenarios only for the platform

1. The database password was changed, and the service goes on for a while. Why?

<details>
<summary>Answer</summary>

PostgreSQL asks for the password only when a connection is opened. The pool keeps its open ones, and they go on.

**The trap:** "it works after the change, so the change was fine". It fails with the next new connection, perhaps hours later.

</details>

2. Would it be better if `/readyz` opened a new connection each time?

<details>
<summary>Answer</summary>

No. Then all copies would be not ready at the same moment, and nobody would answer at all. Now most requests still work. The log and the alerts tell about it.

</details>

3. A container has a read-only filesystem. How can it be evicted for using too much storage?

<details>
<summary>Answer</summary>

By its logs. It writes them to standard output, but the kubelet keeps them in files on the node, and counts them for the pod.

</details>

4. A node is lost. Why are its pods not replaced after 50 seconds, when Kubernetes notices it?

<details>
<summary>Answer</summary>

It could be a short network failure. Each pod tolerates it for 300 seconds by default. A deployment can ask for less with `tolerationSeconds`.

</details>

## Repairs after Part B

1. A test fails once in many runs. Why is "run it 50 times" a bad way to find out why?

<details>
<summary>Answer</summary>

Without a failure you know nothing, and with one you still do not know the order of events. An idea about the order can be forced: hold one side back until the other one has done its step. Then it fails every time, or the idea is wrong.

</details>

2. A worker makes a message visible again and stops. Who could take it?

<details>
<summary>Answer</summary>

Anybody who is asking at this moment, **also the same process**: its second receiver may still have a request open.

**The trap:** "it is stopping, so it takes nothing". It begins no new receive, but the running one can still bring something.

</details>

3. Why could the smoke test not see the hit in `/metrics`, although it had happened?

<details>
<summary>Answer</summary>

The page is up to 300 milliseconds old. For Prometheus this does not matter; for a test that looks right after the request it does.

</details>

## The fifth database role

1. The report only ran `SELECT`, in read-only transactions. Why does it need a role of its own?

<details>
<summary>Answer</summary>

With the role of the API it could read every address, and one mistake in its settings would let it write. And in the database its connections looked like the API's; now everybody sees who keeps the database busy.

</details>

2. Why does the role have no limit of connections, although that would be good practice?

<details>
<summary>Answer</summary>

It is the repair of the scenario `noisy-neighbour`. Dishpatch is made to be broken; on a real system the limit belongs there.

</details>

## The closing run

1. Three incidents were reported as wrong: "the alert of the cause did not fire". Why was it enough to repair the files, without measuring again?

<details>
<summary>Answer</summary>

The alert had fired and was saved. Only its label in the truth was wrong, because the catalog did not say in which queue it is seen. **The trap:** the message sounds like a failed measurement.

</details>

2. The naive diagnosis has 61.9 points on the holdout set and 43.9 on dev. Does it work better on scenarios that nobody has seen?

<details>
<summary>Answer</summary>

No. It has learned nothing, so it cannot be better on one of them. The sets have different scenarios, and six in holdout are few. Compare an AI with the naive one on the same set, not one set with the other.

</details>
