# Dishpatch: the brief for Claude Code

> Read this whole file before doing anything. It is the brief of the project: who I am, what we build, how you work,
> in which order, and what three earlier projects taught us. If something said later in our conversation contradicts
> this file, the later word wins. Start with section 11, "How to start".

---

## 1. Context: who I am, and why this app exists

- I am **Szino** (GitHub: `SziNo`), a junior DevOps engineer. **Talk to me in Hungarian.** Everything in the
  repository (code, comments, docs, commit messages, pull requests) is in **English**, in plain, simple language.
- I built my own EKS platform, `eks-platform-template` (https://github.com/SziNo/eks-platform-template), and three
  projects on it. Two of their apps were **built by Claude Code from a brief like this one**: `SziNo/feedback-insights`
  (Python, React) and `SziNo/timeledger` (Java 25, Spring Boot 4, Angular). Both worked. This is the third round.
- **This app has a special job.** Next I build `aiops-platform-template`: the same platform, plus an **AI-assisted
  incident triage** service. When an alert fires, it collects the metrics, logs, traces, Kubernetes events and the
  last deploys, and a model writes what happened, the likely cause and what to check. **Dishpatch is the system that
  platform watches.** So besides being a decent app, it must:
  1. be **rich to observe**: several services, a queue, an external dependency, a cache, real-time connections,
     traces across all of them;
  2. **fail on purpose, on demand, the same way every time** (fault injection, section 6), so an incident can be
     replayed and the AI's diagnosis scored against a known cause;
  3. come with an **incident catalog** (section 7): each scenario, how to trigger it, what it looks like, the real
     cause. That catalog is the AI's exam.
- **You build the application** (this repository). **Putting it on the platform** (Terraform, Kubernetes manifests,
  the deploy, the live test) **is done later by me, in a chat**, in a separate repository. Design the app so that step
  is easy (section 5). Everything DevOps (the gateway, the CSP, rate limits, Dependabot, the deploy) belongs to the
  platform, not here.
- The bar is high: clean structure, tests that mean something, security by default, docs a reviewer can follow. I
  review every phase. Where you had to guess or choose, say so.
- **Its job is to show the platform**: prefer a smaller, solid feature set over a wide, shallow one. The interesting
  part is how the services talk, fail and recover, not how many screens there are.

## 2. How you work

### Phases, plans, reviews

- **One phase at a time** (section 10). Before a phase: **plan mode**, a short plan (files, order, decisions with the
  rejected alternatives), and **wait for my OK**. Then build it, run every check, update the docs, open a pull request.
- **Stop after every phase.** I review the pull request and merge it myself (the repository has auto-merge; I give
  the command). **Never merge, never push to `main` directly, never force-push.**
- This weekend I will often be busy with something else in another terminal. When I say "go on", continue with the
  next phase's plan; when a question can wait, write it down in the pull request and carry on with the sensible
  default instead of stopping.
- Use a task list for the steps of a phase, so I can follow where you are.
- **Ask when a decision is mine** (scope, a paid service, anything hard to undo). Decide yourself where best practice
  is clear, and write the reason in the notes.
- **Small, reviewable pull requests:** one phase, or part of one if it grows big. A description says what, why, how
  it was checked, and what is left.

### Checks before every pull request

| Area              | Checks                                                                                                                                  |
| ----------------- | --------------------------------------------------------------------------------------------------------------------------------------- |
| backend           | `dotnet build` with warnings as errors and the analyzers on, `dotnet format --verify-no-changes`, the unit tests, the integration tests |
| integration       | against real dependencies in Testcontainers: PostgreSQL 18, Valkey, the SQS emulator; no mocks of the database or the queue             |
| frontend          | lint, type check (`vue-tsc`), tests, production build                                                                                   |
| Docker            | every image builds, runs as a fixed non-root UID with a read-only root filesystem, starts and stops cleanly (a smoke test per image)    |
| workflows         | `actionlint`, `uvx zizmor` clean                                                                                                        |
| Markdown and YAML | `npx --yes prettier@3 --check`                                                                                                          |

- **Never pipe a check's output without `set -o pipefail`** (or without saving the exit code first). `| tail` hid a
  failing test run three times in an earlier project.
- **Commit only after an explicit "all green"**: every check run, each exit code seen and stated as 0. A check that
  could not run is reported as "not run" with the reason, never as "passed".

### Documentation (in every pull request)

- `docs/project-notes.md`: what was built, why (decisions with the rejected alternatives), how it works (short code
  excerpts), the results (test counts, sizes, timings). Every phase ends with `### The code, with its comments`.
- `docs/project-questions.md`: check questions for me about the phase, answers under `<details>`, "**The trap**"
  where the first guess would be wrong.
- `docs/claude-code-log.md`: short and honest: what you did alone, where you were unsure, what I corrected, what
  went wrong.
- `README.md` and `apps/*/README.md` kept up to date. A count (tests, endpoints) is updated in the same pull request,
  or not written at all.

### Security (the repository is public)

- Never in git: `.env`, keys, credentials, tokens, real data. Only `*.example` files.
- No real account IDs, ARNs, e-mail addresses or names in code or docs. Use `123456789012`, `my-user`,
  `admin@example.com`, `203.0.113.10`, restaurants like "Example Bistro".
- Never read or print local credentials (`~/.aws`, `~/.config/gh`, tokens in the environment). No calls to real AWS
  services from this repository.
- GitHub Actions: `permissions: {}` at the top, least privilege per job, actions pinned to a full commit SHA (the
  version in a comment), `persist-credentials: false`, no `pull_request_target` with a checkout of the PR, no
  self-hosted runners.
- Dependencies pinned: NuGet with **lock files** (`packages.lock.json`, restored in locked mode in CI) and central
  package management; `package-lock.json` for the frontend.
- **Logs are data that an AI will read later.** Never log free text a user typed (an order note, a review): it is the
  easiest way to smuggle instructions into the triage model's input (prompt injection). Log ids, statuses, numbers.

### Cost

Nothing in this repository creates paid cloud resources. Locally everything runs in Docker.

---

## 3. What we build

**Dishpatch** (the name is decided: the repository `SziNo/dishpatch`): **food ordering and delivery for a city.**
Customers order from restaurants; the order is paid through an external payment provider; the restaurant's kitchen
accepts and prepares it; a courier picks it up and delivers it; the customer follows every step live.

It is not a real marketplace (no real payments, no real maps). It should look clean and feel alive, but the point is
the **flow across services**, which can be watched, loaded, broken and repaired.

### 3.1 The services

| Service            | What it does                                                                                                                                                                                                    |
| ------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `api`              | the REST API under `/api` (restaurants, menus, cart, orders, the restaurant's order board, admin), the **SignalR hub** for live order status, the call to the payment provider, the outbox that feeds the queue |
| `kitchen-worker`   | takes paid orders from a queue, simulates the restaurant accepting and preparing them (realistic timings per restaurant), sends status changes                                                                  |
| `dispatch-worker`  | assigns a simulated courier to ready orders, moves the delivery along (pickup, on the way, delivered), sends status changes                                                                                     |
| `payment-provider` | **a simulated external payment service** (a separate service on purpose: it plays a third party). Answers authorize / capture / refund with realistic latency; its behaviour is configurable (section 6)        |
| `frontend`         | Vue 3 single-page app: customers, the restaurant's order board, a small admin area                                                                                                                              |
| `loadgen`          | a load generator (k6 scripts in an image): simulated customers browsing and ordering, with traffic profiles (steady, lunch peak, spike)                                                                         |

The flow: the customer places an order → `api` authorizes the payment at `payment-provider` (with timeouts, retries
and a circuit breaker) → the order and an **outbox** row are written in one transaction → a relay publishes the event
to the **kitchen queue** → `kitchen-worker` accepts and prepares it → the **dispatch queue** → `dispatch-worker`
delivers it. Every status change goes to a **status queue**; whichever `api` pod takes it pushes it to the customer
through SignalR, and the **Valkey backplane** reaches the pod that holds the customer's connection. Each queue has a
**dead-letter queue**.

### 3.2 Roles

- **customer**: browses, orders, follows their own orders.
- **restaurant staff**: sees and manages the order board of their restaurant only.
- **admin**: restaurants, menus, users' roles, a read-only overview.
- Roles come from the token's groups claim (its name is configurable: `cognito:groups` on Cognito, `groups` on
  Keycloak); the user's restaurant (for staff) lives in the app's database.

### 3.3 Features

| Area              | What                                                                                                                                  |
| ----------------- | ------------------------------------------------------------------------------------------------------------------------------------- |
| Restaurants       | list with cuisine, opening hours, delivery time estimate; closed restaurants cannot take orders                                       |
| Menu              | categories, dishes, prices, availability; **cached in Valkey** (the cache is part of the story: a cold or disabled cache shows)       |
| Cart and checkout | a cart per customer, checkout with a simulated card, the payment result shown clearly (declined, timed out, provider down)            |
| Live tracking     | the order's timeline updated live (SignalR): paid, accepted, preparing, ready, picked up, on the way, delivered; reconnects by itself |
| Order board       | restaurant staff: incoming orders live, accept / reject, mark ready (the worker simulates this when nobody is signed in)              |
| Admin             | restaurants and menus, roles, an overview: orders per status, the queues' depth (from the app's own metrics)                          |

### 3.4 The data

A deterministic generator (a fixed seed): about **12 restaurants** with different cuisines, menus and kitchen speeds,
a pool of simulated couriers, demo customers. A command of the image (`seed-demo`), also used by the tests. The
Keycloak realm export for local runs holds the same demo users.

---

## 4. The application

### 4.1 Stack (decided)

- **Backend:** **.NET 10** (LTS), **C#**, **ASP.NET Core** (minimal APIs or controllers: propose one), **SignalR**,
  **EF Core 10** with **Npgsql**, migrations shipped as a **migration bundle** or a `migrate` command, **Polly**
  (`Microsoft.Extensions.Http.Resilience`) for the payment calls, the **AWS SDK for .NET** for SQS (the endpoint
  configurable, so a local emulator works), **OpenTelemetry .NET** (traces, metrics, log correlation).
- **Database:** **PostgreSQL 18**, locally and in tests (Testcontainers, the same major version as production).
- **Cache and SignalR backplane:** **Valkey** (Redis-compatible; ElastiCache offers it, cheaper than Redis there).
- **Queues:** **Amazon SQS** in production; locally an SQS-compatible emulator (ElasticMQ, or LocalStack: propose one).
- **Identity:** any **OpenID Connect** provider. Locally **Keycloak** with an imported realm and demo users; later
  **Amazon Cognito**. **The app must not know which one it is**: issuer, audience, client id and claim names from
  configuration.
- **Frontend:** **Vue 3** with **TypeScript** (strict), **Vite**, **Vue Router**, **Pinia**, **PrimeVue** for the
  components, **`oidc-client-ts`** for the sign-in (Authorization Code + PKCE), **`@microsoft/signalr`** for live
  updates. API types generated from the backend's OpenAPI document, with a drift check in CI.
- **Load:** **k6**.
- **Local observability:** the `grafana/otel-lgtm` image (Grafana, Prometheus, Loki, Tempo, an OpenTelemetry
  collector in one container), so traces, metrics and logs can be seen locally, the way the platform will show them.

### 4.2 The database

- **Two kinds of roles at least:** the **owner** (runs the migrations, owns the tables) and the **app's roles** (no
  ownership, only the rights they need). Propose whether `api` and the workers share one role or get their own
  (least privilege says separate; say what it costs).
- **The setup SQL** (roles, schema), run by an administrator before the migration, **must be safe to run again** and
  **must work for an administrator that only has `CREATEROLE`** (RDS's master user is not a superuser). The previous
  project's script worked in every test (run as a superuser) and would have failed on RDS: since PostgreSQL 16, a
  `CREATEROLE` user cannot create a schema owned by another role without the `SET` option, and may not even name
  `NOSUPERUSER` in `ALTER ROLE`. **Test it as a non-superuser.**
- The outbox table and its relay: no event lost if the process dies between the write and the publish; duplicates
  possible, so **every consumer is idempotent** (an inbox / processed-message table, or idempotent state transitions).

### 4.3 Observability (the heart of the project)

- **Traces across everything:** HTTP in and out, EF Core, Valkey, SQS publish and receive. The **trace context goes
  inside every queue message** (SQS message attributes, W3C `traceparent`), so one order is **one trace** from the
  click to "delivered", across `api`, `payment-provider`, `kitchen-worker` and `dispatch-worker`. The exporter
  (OTLP) and its endpoint come from configuration; without an endpoint, tracing is off and nothing breaks.
- **Metrics in Prometheus format** on the management port, **histograms** where latency matters (HTTP, the payment
  call, queue wait, delivery time), so the platform can compute p95 and SLOs. Route templates as labels, never raw
  paths. Business metrics with stable names, for example: orders created / paid / failed, payment attempts by result,
  the circuit breaker's state, messages processed by result, the age of the oldest message, dead-lettered messages,
  SignalR connections, cache hits and misses. **Choose the exporter** (OpenTelemetry's Prometheus exporter, or
  `prometheus-net` with OpenTelemetry for traces) and write why; check whether the one you choose is still a
  pre-release.
- **JSON logs** on stdout with `trace_id` and `span_id` on every line, so a log line leads to its trace. The request
  log has `logger`, `method`, `path` (the template), `status`, `durationMs`, `ip`, `requestId`, `userId` (an id, never
  a name or e-mail). Keep these names stable and documented.
- **SLIs written down** in the notes (what "good" means): order placement success rate, the API's p95, the time from
  "paid" to "accepted", the time to "delivered". The platform turns them into SLOs and burn-rate alerts.
- **A runbook per expected alert** (`docs/runbooks/`): what it means, what to check, how to fix. The triage AI will
  link to them.

---

## 5. Where it will run, so you design for it

You do **not** write Terraform, Kubernetes manifests or deploy workflows here; but these facts shape the app:

| Later, on AWS                                                                                                       | What it means for the app now                                                                                                                           |
| ------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------- |
| EKS, pods on spot nodes that can disappear with a 2-minute warning                                                  | stateless processes, graceful shutdown on SIGTERM, safe to run 2-6 copies of `api` and of each worker; a worker stops taking messages, then finishes    |
| the frontend on S3 + CloudFront; CloudFront sends `/api/*` to the backend                                           | a static build; the frontend calls **relative** `/api/...` paths, the SignalR hub included (`/api/hubs/...`)                                            |
| **WebSockets through CloudFront and the Envoy gateway**                                                             | SignalR over WebSockets, with a fallback; reconnect with backoff; a pod that goes away must not lose a customer's updates                               |
| a **strict Content-Security-Policy** set by CloudFront (`default-src 'self'` and the like)                          | no inline script, nothing from another origin; **find out and document exactly what Vue, PrimeVue and SignalR need** (styles, `connect-src` for `wss:`) |
| **Cognito** as the identity provider; the gateway may check the JWT before the app                                  | the app checks the JWT too; issuer, audience, client id, claim names from configuration                                                                 |
| RDS PostgreSQL with TLS, separate database users, passwords from Secrets Manager (environment variables)            | the connection parts and the TLS mode from environment variables; the CA bundle can be given by path                                                    |
| ElastiCache (Valkey) with TLS and an auth token; SQS queues with dead-letter queues; IAM through Pod Identity       | endpoints, queue URLs, TLS on/off from the environment; **no static AWS keys**: the SDK's default credential chain                                      |
| one image per service; `api` also runs as `migrate` (an Argo CD hook before every deploy) and the operator commands | migrations **never** at start; `seed-demo` and the setup SQL are separate, explicit steps                                                               |
| Argo CD (GitOps); a Horizontal Pod Autoscaler; Karpenter                                                            | quick, predictable start; requests and memory known and written down                                                                                    |
| Prometheus, Loki, Grafana, **Tempo** (traces), the AI triage service                                                | the observability of 4.3; stable names; logs without user-typed text                                                                                    |

### 5.1 The platform contract (follow it from the first commit)

- HTTP services on **port 8080**; health and metrics on a **separate management port (8081)**, never under `/api`,
  never reachable through CloudFront. Workers have only the management port.
- **`/healthz`** (the process is alive; it must **not** touch a dependency), **`/readyz`** (the dependencies it needs
  to do its job answer: for `api` the database; decide and document for each service), **`/metrics`** on the
  management port.
- **A fixed numeric non-root UID** (the .NET chiseled images' `app` user, 1654, is fine; write it down), a
  **read-only root filesystem** (only `/tmp` writable).
- **The start time measured** per image and written in the notes (the platform needs it for a `startupProbe`); try
  ReadyToRun or Native AOT where it fits and measure the difference.
- **Graceful shutdown:** on SIGTERM `api` finishes its requests within 25 seconds and closes SignalR connections
  cleanly; a worker stops receiving and finishes the message in hand.
- **Configuration only from environment variables** (and the fault file of section 6), validated at start with a
  clear error.
- **The client IP** from `X-Forwarded-For`, trusted only from configurable ranges (default: private ranges).
- **Errors** as `application/problem+json` (RFC 9457), never a stack trace to the client.
- `HEAD` on `GET` routes: decide and document it.

---

## 6. Fault injection (designed in, from the start)

The platform's AI must be tested on real failures that can be repeated. Every service has **named faults** that can
be switched on **from configuration only**, never from an HTTP endpoint reachable from outside.

- **How they are switched:** a fault file (JSON or YAML) mounted from a ConfigMap, **reloaded when it changes**
  (`IOptionsMonitor` or similar), plus a master switch environment variable (`DISHPATCH_FAULTS_ENABLED`, default
  off). Turning a fault on is then a commit in the platform repository: the AI should find "the last change" in git,
  which is part of the test.
- **Every active fault is visible**: a log line when it turns on or off, and a metric (`faults_active{fault="..."}`),
  so the evaluation can check whether the AI found the injected cause or only the symptom (the metric is for the
  scoring, not a hint for the AI: the platform can hide it from the triage service).
- **The faults (at least):**

| Fault                   | Where            | What it does                                                                   |
| ----------------------- | ---------------- | ------------------------------------------------------------------------------ |
| `payment.latency`       | payment-provider | adds seconds of delay to a share of calls (timeouts, retries, circuit breaker) |
| `payment.errors`        | payment-provider | answers 5xx to a share of calls                                                |
| `payment.down`          | payment-provider | refuses connections                                                            |
| `db.slow-query`         | api              | one endpoint's query gets slow (e.g. `pg_sleep`), connections pile up          |
| `db.pool-leak`          | api              | holds connections without returning them, the pool runs dry                    |
| `cache.disabled`        | api              | the menu cache is bypassed: load moves to the database                         |
| `memory.leak`           | api or a worker  | keeps allocating and holding memory, toward the container's limit (OOMKilled)  |
| `cpu.burn`              | api              | burns CPU per request (the HPA and Karpenter react)                            |
| `threadpool.starvation` | api              | blocking calls on thread pool threads (sync-over-async), latency climbs        |
| `kitchen.poison`        | kitchen-worker   | a message with a certain dish makes the handler throw: retries, then the DLQ   |
| `kitchen.slow`          | kitchen-worker   | processing slows down, the queue's age grows                                   |
| `dispatch.stuck`        | dispatch-worker  | stops completing deliveries (orders stay "on the way")                         |
| `signalr.drop`          | api              | drops a share of live connections (reconnect storms)                           |

- A bad deploy is also a scenario, without a fault: for example a wrong environment variable that makes `/readyz`
  fail. The catalog (section 7) describes how to do it on the platform.

## 7. The incident catalog

`docs/incidents/`, one file per scenario, the same structure each time:

- **Trigger:** which fault, with which settings (or which change), and the load profile to run with it.
- **Symptoms:** what a person or the platform sees: which metrics move, which alerts should fire, what the logs and
  traces show.
- **The real cause**, and the chain from the cause to the symptoms.
- **What a good diagnosis says** (the key facts), and what a wrong but tempting one would say (for example "the
  database is slow" when the payment provider's latency holds the connections).
- **The fix**, and how to check it worked.

At least **10 scenarios**, from easy (`payment.down`) to hard (a fault in one service whose symptom shows in another:
`dispatch.stuck` looks like a SignalR problem to a customer). Each one **tested locally** with `docker compose` and the
load generator, and the result written down (the metrics' values, the alerts' names you would expect).

---

## 8. The repository

- **This folder** becomes the repository **`SziNo/dishpatch`**, public, made in A0.
- **Layout:** `apps/api/`, `apps/kitchen-worker/`, `apps/dispatch-worker/`, `apps/payment-provider/`,
  `apps/frontend/`, `apps/loadgen/`, shared .NET code in a library under `apps/` (for example `apps/shared/`), one
  `.sln` (or `.slnx`) under `apps/`, `apps/compose.yaml`, `apps/scripts/`, `.github/workflows/`, `docs/`.
  **Everything in `apps/` must be self-contained:** nothing in it may depend on a file outside it, because the folder
  is copied into the platform repository unchanged later (a CI check enforces it, as in the previous project).
- **`CLAUDE.md`** (made in A0): the standing rules of section 2 and the platform contract of 5.1, short, so every
  session starts with them.
- **This file** moves to `docs/project-brief.md` in A0, unchanged.
- MIT license; commits with my GitHub noreply e-mail address, set for this repository only.

---

## 9. Lessons from the three earlier projects (do not repeat them)

1. **A pipe hides exit codes.** `set -o pipefail`, or no pipe.
2. **A process that runs before the app** (the setup SQL, the migration) has its own identity and needs nothing that
   only the app creates: the first deploy goes into an empty environment. And it must work with the rights it will
   really have (section 4.2).
3. **Two copies must survive one node disappearing:** no state in the process, safe to run twice.
4. **The tests that found real bugs ran against real dependencies**, not mocks.
5. **A count in a README goes stale:** update it in the same pull request, or do not write it.
6. **The log's and the metrics' names are the dashboard's (and now the AI's) whole basis:** stable, documented.
7. **Liveness never depends on a dependency** (an outage would restart every pod at once); readiness does.
8. **A test is only as good as its likeness to the real wiring.** Test the metrics, the security, the trace
   propagation and the fault switches through the real application host (`WebApplicationFactory`), not by calling a
   class directly.
9. **Everything that differs between environments comes from the environment**: URLs, issuer, client ids, queue
   URLs, endpoints. The platform's manifests are public; anything with an account id cannot be in them.
10. **`apps/*/README.md`** per service (endpoints, settings, commands, how to test) saved many questions later.
11. **Package registries throttle CI** (Maven Central answered 429 in the last project): cache NuGet and npm in CI,
    and pass the caches into the Docker builds instead of downloading everything in every build.
12. **Measure, do not guess**: the last project had a claim about the JVM's start that a measurement disproved.
    Every number in the notes (start time, memory, image size) comes from a run, with the command that produced it.

---

## 10. Phases

Each phase ends with a pull request, the docs updated (notes, questions, the log) and my review.

| Phase   | What                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| ------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **A0**  | the repository: `git init`, `.gitignore`, `gh repo create SziNo/dishpatch --public --source .`; `CLAUDE.md`; `docs/` with the notes, questions and log; this file → `docs/project-brief.md`; a README skeleton                                                                                                                                                                                                                                                                |
| **A1**  | the .NET skeleton: the solution, the shared library (settings validation, JSON logs with trace ids, the request log, health and metrics on 8081, problem+json, OpenTelemetry), `api` with a version endpoint, its Dockerfile and smoke test, the first tests, a minimal CI with the `apps/` self-contained check                                                                                                                                                              |
| **A2**  | the data model, the migrations, the setup SQL (idempotent, non-superuser, tested), the roles, `seed-demo`, Testcontainers tests                                                                                                                                                                                                                                                                                                                                               |
| **A3**  | sign-in: JWT validation, Keycloak in compose with the realm import, roles from the groups claim, staff and their restaurant, the 401/403 cases                                                                                                                                                                                                                                                                                                                                |
| **A4**  | restaurants, menus (with the Valkey cache), cart, checkout, `payment-provider` and the resilient payment call (timeouts, retries, circuit breaker), its metrics and traces                                                                                                                                                                                                                                                                                                    |
| **A5**  | the asynchronous flow: the outbox and its relay, SQS (the emulator locally), `kitchen-worker` and `dispatch-worker`, idempotent consumers, dead-letter queues, **the trace context through the queues** (one order = one trace)                                                                                                                                                                                                                                               |
| **A6**  | live tracking: the SignalR hub, the status queue, the Valkey backplane, reconnects, graceful shutdown of connections; tested with two `api` instances                                                                                                                                                                                                                                                                                                                         |
| **A7**  | the frontend frame: Vue, the OIDC sign-in, the layout, restaurants, menu, cart, checkout                                                                                                                                                                                                                                                                                                                                                                                      |
| **A8**  | the frontend: live order tracking, the restaurant's order board, the admin area, a kind 429 and the payment errors                                                                                                                                                                                                                                                                                                                                                            |
| **A9**  | fault injection in every service (section 6), the load generator with its profiles, the first incident scenarios tested locally                                                                                                                                                                                                                                                                                                                                               |
| **A10** | the full `compose.yaml` with `otel-lgtm`; the complete CI (backend, frontend, images, workflow lint, the OpenAPI drift); the CSP measured in a browser; the start times and memory measured                                                                                                                                                                                                                                                                                   |
| **A11** | wrap-up: the incident catalog completed (10+), the runbooks, the docs, and the **"Before the platform" list**: everything the platform must provide (Cognito and its claims, RDS and the database users, ElastiCache Valkey, the SQS queues and DLQs, the IAM of each service, WebSockets through CloudFront and Envoy, the CSP, the start times for the probes, Tempo and the OTLP endpoint, the metric names and SLIs for the dashboards and alerts, the faults' ConfigMap) |

After A11 your part is done. The platform phases happen in the AIOps platform's project repository, in a chat, by me.

---

## 11. How to start

1. Read this whole file. If something is unclear or you think it is wrong, **ask first**.
2. Check with me, briefly: the services and the flow (3.1), the stack (4.1: tell me if a version or a library here is
   out of date or still a pre-release), the decisions you want to settle now (controllers or minimal APIs, the SQS
   emulator, the metrics exporter, shared or separate database roles for the workers), the phases (10).
3. Then phase **A0**, in plan mode first.
