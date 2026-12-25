# Project notes

What was built, why, how it works, and the results, phase by phase. The brief is
[`project-brief.md`](project-brief.md); where these notes and the brief differ, these notes are the later word.

## Decisions made before A0

Szino and Claude Code settled these before the repository existed (section 11 of the brief). The versions were read
from the package registries on 2026-12-25.

### Versions

- **.NET 10** (10.0.16, SDK 10.0.405). .NET 11 is out, but it is an STS release and its support ends on the same day
  as .NET 10's (2028-11-14), so moving would gain no time. Every package tied to the .NET version stays on 10.x, and
  so does the browser's `@microsoft/signalr`.
- **PostgreSQL 18**, as the brief says, although 19 is out: tests and production use the same major version.
- **Valkey 9.0**, which ElastiCache has offered since May 2026. The exact version is pinned in A4.
- **TypeScript:** `openapi-typescript` 7 needs TypeScript 5, while the newest is 7. The type generator will be a small
  package of its own; the app's version is chosen in A7, after trying `vue-tsc` with it.

### The component library: Vuetify instead of PrimeVue

The brief named PrimeVue. PrimeVue 5 (July 2026) is no longer MIT: it needs a licence key, and the free Community
licence must be renewed every year. A key does not belong in a public repository.

| Question            | Vuetify                                                            | PrimeVue 4                         |
| ------------------- | ------------------------------------------------------------------ | ---------------------------------- |
| Licence             | MIT                                                                | MIT (version 5 is commercial)      |
| Newest release      | 4.4.2, 2026-12-23                                                  | 4.5.5, 2026-04-08, none since then |
| Pace                | several stable releases in every month of 2026                     | stopped before version 5 came out  |
| Security advisories | three in GitHub's database, all fixed, none affects version 3 or 4 | none in GitHub's database          |
| Vue                 | `^3.5.0`, and already `^3.6.0`                                     | not compared: the pace decided     |

**Chosen: Vuetify 4.** Rejected: PrimeVue 4.5.5 (the next security problem might never be fixed), PrimeVue 5 (the licence key).
"No open advisory" means none is published, not that none exists. What Vuetify's runtime styles need from the
Content-Security-Policy is measured in a browser in A10.

### Backend choices

- **Minimal APIs**, with route groups and typed results: less code and a good OpenAPI document. Rejected: controllers,
  more structure than this API needs.
- **ElasticMQ 1.7.1** as the local SQS (the native image). Version 2.0.0 is only a release candidate. Rejected:
  LocalStack, whose repository is archived and whose image now needs an account and a token.
- **Metrics: OpenTelemetry's Prometheus exporter.** It is still a **pre-release** (1.22.0-beta.1), so its version is
  pinned, the code uses only .NET's own `Meter` API (the exporter can be replaced), and a test fixes the metric names.
  Rejected: `prometheus-net`, a stable release, but its repository has had no push since April 2024.
- **SQL traces: `Npgsql.OpenTelemetry`** (stable). Rejected: the EF Core instrumentation, still a beta. The Redis
  instrumentation is also a beta, but has no stable alternative: accepted, with a pinned version.
- **Four database roles:** the owner, `api`, `kitchen` and `dispatch`. Only `api` writes the orders. A worker writes only
  its own tables, and its status changes go back through the status queue. The cost: four passwords and a longer setup
  SQL. Rejected: one shared role, with which a faulty worker could change any order.
- **The setup SQL's test** (A2, also in CI): all four roles, run by an administrator with only `CREATEROLE`, twice in a
  row, with a password change.

### Phases

- The brief had no phase for the backend of the admin area and of the order board. The admin API goes into A4, the
  order board API into A5.
- A4 and A5 are split into two pull requests each.
- The OpenAPI drift check moves from A10 to A7, where the frontend first uses the generated types. `compose.yaml` grows
  with every phase instead of arriving in A10.

### How the work goes

- Szino merges A0. From A1 on, Claude Code works on its own, with auto-merge after a green CI. `CLAUDE.md` has the rules.
- One exception: Claude Code stops after A1's pull request, before auto-merge, so that Szino can check the ruleset.
- Dependabot: alerts and security updates only. Version updates belong to the platform repository.

## A0: the repository

### What was built

- The repository, with `CLAUDE.md`, the README skeleton, these docs and the MIT license.
- The brief moved to `docs/project-brief.md` with its content unchanged.
- The GitHub settings, the same as on Timeledger: squash merge only, auto-merge allowed, the branch deleted after the
  merge, secret scanning with push protection, Dependabot alerts and security updates, a read-only workflow token.
- The ruleset `protect-main`, which nobody can bypass: pull requests only, no deletion, no force-push, review threads
  must be resolved.

### Decisions

- **An empty first commit went straight to `main`.** A pull request needs a branch to go into. It was pushed before the
  ruleset existed, and it is the only direct push. Rejected: putting A0 itself on `main`, which would skip the review.
- **The ruleset has no required checks yet**, because no CI exists that could report them: a required check that never
  reports blocks every merge. A1 adds the CI, then the checks.

### Results

The checks for this phase are Prettier, gitleaks over the whole history, and a byte comparison of the brief. The .NET,
frontend, Docker and workflow checks have nothing to check yet.

### The code, with its comments

The rule from `.gitignore` that keeps secrets out, and still lets the examples in:

```gitignore
# Secrets and local settings: only *.example files go into git
.env
.env.*
!*.example
```

The order matters: the last matching line wins, so `!*.example` has to come after `.env.*`.

## A1: the .NET skeleton

### What was built

- The solution under `apps/`: the shared library, `api` with `GET /api/version`, and a test project for each.
- The platform contract in the shared library: settings, JSON logs, the request log, the management port, problem+json,
  metrics, traces, the client's IP, `HEAD`, the graceful shutdown. [`apps/shared/README.md`](../apps/shared/README.md) is
  the reference for the names.
- The `api` image, a smoke test for any image, and a script that measures the start.
- The CI with three jobs: `backend`, `image` and `lint`.

### Decisions

- **The connection's port decides what is management**, not `RequireHost("*:8081")`. That one reads the `Host` header, so
  a client could reach `/metrics` on the public port by writing `Host: x:8081`.
- **Our own JSON log formatter.** The built-in one nests the fields under `State` and the trace id under `Scopes`, and
  its scopes hold the raw request path. Rejected: Serilog, one more dependency for about a hundred lines.
- **What a client types stays out of logs and spans**, not only order notes: the path, the query, the user agent, the
  host, an unknown HTTP method, and an `X-Request-Id` that is not a UUID. Server spans keep a fixed list of attributes, so
  a new attribute in a library update is dropped until somebody allows it. The cost: a 404 does not say which path was
  asked for.
- **Probes and scrapes are not in the request metrics.** They are quick and frequent, and would improve the p95.
- **The runtime metrics come from .NET's own `System.Runtime` meter**, without one more package.
- **Settings stop at the first start, with every problem at once**, and `appsettings.json` is not read at all.
- **NuGet advisories are warnings, not errors.** A new advisory would otherwise stop unrelated pull requests.
  Dependabot's alerts follow them up.
- **The `image` job builds from a copy of `apps/` outside the repository** (`git archive`), exactly what the platform
  will do. The text check for `../` runs too, because its message is clearer.
- **xunit.v3 on Microsoft.Testing.Platform**, chosen in `global.json`.

### Results

Measured on 2026-12-25 on the developer's machine (WSL2), 7 starts each, 256 MB of memory:

| Image                    | Size   | Ready, 1 CPU (median) | Ready, 0.25 CPU (median) |
| ------------------------ | ------ | --------------------- | ------------------------ |
| with ReadyToRun (chosen) | 186 MB | 438 ms                | 1173 ms                  |
| without                  | 183 MB | 468 ms                | 1351 ms                  |

```bash
apps/scripts/measure-startup.sh dishpatch-api:local 7 1      # and 0.25 instead of 1
```

- "Ready" is the time from `docker start` to the first 200 on `/readyz`. The memory after the start was 22 to 24 MiB in
  every case.
- **ReadyToRun helps only a little here** (30 ms with one CPU): the framework in the base image is already compiled
  ahead of time, and our own code is still small. It is kept because it costs 3 MB, and is measured again in A10.
- Native AOT was not tried for `api`: EF Core comes in A2, and its support for AOT is still experimental. The candidate
  is `payment-provider` (A4b).
- To see whether the tests notice a mistake, six were made on purpose in copies of the code: the port check by `Host`, no
  cleaning of the spans, probes counted in the metrics, no explicit `UseRouting`, no exception handler, and an ignored
  `X-Request-Id`. Each one made at least one test fail.

### For the platform

- **To check on the platform:** the client's IP behind CloudFront. With a VPC origin, CloudFront reaches the gateway from a
  private network interface, so the last hop is a private address, and the VPC's range in `DISHPATCH_TRUSTED_PROXIES` is
  probably enough, without CloudFront's ranges (it was on Timeledger). Corrected by Szino in A2: the first version of
  this note called CloudFront's ranges a requirement.
- A short `preStop` sleep is needed before SIGTERM (see the shared README).

### The code, with its comments

The order of the middleware, from `DishpatchDefaults.cs`:

```csharp
// First: the management port leaves the pipeline here, without a request log.
app.UseManagementPort(settings);
app.UseForwardedHeaders();
app.UseMiddleware<RequestIdMiddleware>();
// Outside the exception handler, so it sees the final status.
app.UseMiddleware<RequestLogMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();
// Before routing. The explicit UseRouting matters: without it WebApplication would route first.
app.UseMiddleware<HeadMiddleware>();
app.UseRouting();
```

The route of a failed request, from `RequestInfo.cs`:

```csharp
// The exception handler clears the request's endpoint, but keeps the original one in its
// feature, so a failed request still has its template.
var endpoint = context.Features.Get<IExceptionHandlerFeature>()?.Endpoint ?? context.GetEndpoint();
return (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? Unmatched;
```

## A2: the data model and the database

### What was built

- **`apps/db/setup.sql`**: the four roles, three schemas and the closed doors around them. It runs before the first
  migration, and again whenever a password changes.
- **`Dishpatch.Data`**: the model, the connection settings and the migrations, for every service.
- **Two commands in the `api` image**: `migrate` and `seed-demo`.
- **`/readyz` of `api`** asks the database.
- **The demo city**: 12 restaurants, 18 users, 8 couriers.
- **`apps/compose.yaml`**, its first version: PostgreSQL, the setup, the migration, the seed, the API.

### Decisions

- **One schema per service** (`dishpatch` for the API, `kitchen`, `dispatch`), all owned by `dishpatch_owner`. A role has
  `USAGE` on its own schema only, so a forgotten grant cannot open another service's tables.
- **The role names are fixed**, not settings. The migrations grant rights to them, and a migration must do the same
  everywhere. The passwords are settings.
- **The setup never names `NOSUPERUSER` and the like.** A new role has no such right anyway, and only a superuser may
  write the word. Instead, the script stops when one of the roles already has a server-wide right.
- **The administrator takes the `SET` right on the owner and gives it back** in the same transaction. PostgreSQL 16 and
  later need it to create a schema for another role.
- **The administrator must own the database**, besides `CREATEROLE`. The master user of RDS does, if the database was
  made with the instance.
- **The local stack and the tests use such an administrator too** (`db/local-admin.sql`). The container's superuser makes
  it and is not used again, so a script that needs more fails here first.
- **The grants are a migration of their own, table by table.** `RightsTests` holds the complete list of rights and fails
  on any difference. Rejected: `ALTER DEFAULT PRIVILEGES`, which gives every new table the same rights.
- **`migrate` is a command, not a migration bundle.** A bundle is one more binary to build and scan; the command uses the
  same image, settings and logs.
- **A lock of our own around the commands.** See "What went wrong" below.
- **Money is whole cents.** The status is text with a check constraint: readable in SQL, and safe when the enum changes.
- **An order reaches a status once at most**: the primary key of `order_events` is the order and the status. A message
  that arrives twice cannot add a step.
- **Demo ids come from names** (a hash), not from a random generator, so a new dish does not change the others. A test
  fixes one id, because the Keycloak realm and the load generator will use them.
- **`seed-demo` never changes data that is there.** If the demo data exists, it does nothing.
- **Tracing SQL needs no package.** `Npgsql.OpenTelemetry` (chosen before A0) only registers the source by its name,
  "Npgsql", so the shared library writes the name.
- **Left for later:** the cart and the payment columns (A4b) and the workers' own state (A5).

### What went wrong, and what it taught

- **Two `migrate` at once failed on an empty database**, although EF Core has a lock for this: the second one stopped
  with a duplicate key in the history table. Now each command first takes a PostgreSQL advisory lock.
- **`/readyz` took 44 seconds when the database hung**, although its limit was 2. To cancel a query, the driver opens a new
  connection to the same hanging server, and waits for that too. A Kubernetes probe would only have seen its own timeout,
  and every probe would have held one more connection. Now the check stops waiting after 2 seconds, and the next probes
  wait for the same query. Measured with `docker pause`: 1.9 to 2.0 seconds.

### Results

- 61 tests: 29 for `api`, with PostgreSQL 18.7 in containers, and 32 for the shared library.
- The start, measured on 2026-12-25 on the developer's machine (WSL2), 7 starts each, 256 MB of memory:

| CPU  | Ready (median) | In A1   | Memory after the start |
| ---- | -------------- | ------- | ---------------------- |
| 1    | 479 ms         | 438 ms  | 25 to 28 MiB           |
| 0.25 | 1634 ms        | 1173 ms | 26 to 27 MiB           |

- The image is 213 MB (186 MB in A1): EF Core and Npgsql. The command is in `apps/api/README.md`.
- Five mistakes made on purpose in copies each failed a test: no `SET` right, `NOSUPERUSER` in the script, one grant too
  many, no lock, and `PUBLIC` left on the database.

### For the platform

- `setup.sql` runs with `psql`, as the master user, before `migrate`. It needs the four passwords.
- A readiness probe needs `timeoutSeconds: 3` or more: the default of 1 is less than the check's own limit of 2.
- If the server logs statements (`log_statement`), it also logs the `ALTER ROLE ... PASSWORD` lines. The default does not.

### The code, with its comments

From `db/setup.sql`:

```sql
-- Since PostgreSQL 16 the creator of a role may manage it, but not act as it. Creating a schema
-- for the owner needs that SET right, so take it here and give it back at the end.
GRANT dishpatch_owner TO CURRENT_USER WITH INHERIT FALSE, SET TRUE;
```

From `DatabaseExtensions.cs`:

```csharp
lock (_lock)
{
    if (_running.IsCompleted)
    {
        _running = Ping();
    }

    running = _running;
}

// Stops waiting after the check's timeout, but does not cancel the query.
await running.WaitAsync(cancellationToken);
```
