# Dishpatch

Food ordering and delivery for a city: customers order from restaurants, an external provider takes the payment, the
kitchen prepares the order, a courier delivers it, and the customer follows every step live.

It is not a real marketplace (no real payments, no real maps). It exists to be **watched, loaded, broken and
repaired**: several services, queues, a cache and live connections, with one trace per order, faults that can be
switched on from configuration, and a catalog of incidents with their known causes.

## Status

The phases A0 to A11 built the system. Part B makes it a better target for testing an AIOps platform. Each phase is one or two pull requests.

| Phase | What                                                                          | Status      |
| ----- | ----------------------------------------------------------------------------- | ----------- |
| A0    | the repository, the docs                                                      | done        |
| A1    | the .NET skeleton, `api` with its image, minimal CI, the ruleset's checks     | done        |
| A2    | data model, migrations, the setup SQL and the database roles, `seed-demo`     | done        |
| A3    | sign-in, Keycloak, roles, staff and their restaurant                          | done        |
| A4a   | restaurants, menus with the cache, the admin API                              | done        |
| A4b   | cart, checkout, `payment-provider`, the resilient payment call                | done        |
| A5a   | the outbox and its relay, the queues, `kitchen-worker`                        | done        |
| A5b   | `dispatch-worker`, the order board API, one order as one trace                | done        |
| A6    | live tracking with SignalR and the Valkey backplane                           | done        |
| A7    | frontend: sign-in, restaurants, menu, cart, checkout, the OpenAPI drift check | done        |
| A8    | frontend: live tracking, the order board, the admin area                      | done        |
| A9a   | fault injection in every service                                              | done        |
| A9b   | the load generator, the first incident scenarios                              | done        |
| A10a  | a copy that is not ready takes no messages; the Dependabot alerts             | done        |
| A10b  | the full local stack with observability, the complete CI, measurements        | done        |
| A11   | the incident catalog, the runbooks, the "Before the platform" list            | done        |
| B1    | a consumer that pauses when a dependency is away                              | done        |
| B2    | change events, the offline dataset of incidents                               | done        |
| B3    | the format of a diagnosis, the scorer                                         | done        |
| B4    | a day's traffic, slow and flapping faults                                     | done        |
| B5    | the service catalog, SLOs as code                                             | done        |
| B6    | prompt injection                                                              | done        |
| B7    | a bad release                                                                 | done        |
| B8    | a noisy neighbour                                                             | not started |
| B9    | scenarios only for the platform                                               | not started |

## Stack

- Backend: .NET 10, ASP.NET Core (minimal APIs), SignalR, EF Core 10 with Npgsql, Polly, OpenTelemetry.
- Data: PostgreSQL 18, Valkey, Amazon SQS (ElasticMQ locally).
- Identity: any OpenID Connect provider (Keycloak locally, Amazon Cognito on the platform).
- Frontend: Vue 3 with TypeScript, Vite, Pinia, Vuetify.
- Load: k6.

## Layout

```text
apps/api/               the REST API and the SignalR hub    (from A1)
apps/shared/            the shared .NET library             (from A1)
apps/payment-provider/  the simulated payment service       (from A4b)
apps/kitchen-worker/    accepts and prepares orders         (from A5a)
apps/dispatch-worker/   delivers orders                     (from A5b)
apps/frontend/          the Vue app                         (from A7)
apps/loadgen/           the load generator                  (from A9)
docs/                   brief, notes, questions, the log, the incident catalog
```

## Run it

With Docker:

```bash
docker compose --file apps/compose.yaml up --build --detach
curl http://localhost:8080/api/version       # health and metrics are on http://localhost:8081
docker compose --file apps/compose.yaml down # add --volumes to delete the data too
```

Keycloak is on http://localhost:8180 with demo users: `customer-1` to `customer-5`, `staff-bistro` and one more for every
restaurant, and `admin`. The password of each is `dishpatch`. The frontend:

```bash
cd apps/frontend && npm ci && npm run dev    # http://localhost:5173
```

With Grafana, Prometheus, Loki and Tempo (an image of almost 4 GB):

```bash
docker compose --file apps/compose.yaml --file apps/compose.observability.yaml up --build --detach
```

Then http://localhost:3000, "Explore": an order's trace is in Tempo, and its log lines are in Loki with
`{service_name=~"dishpatch-.+"} | trace_id="..."`.

To send simulated customers, or to break something on purpose, see `apps/loadgen/README.md` and `docs/incidents/`.

## Documentation

- [`apps/api/README.md`](apps/api/README.md): the API: endpoints, tests, the image.
- [`apps/frontend/README.md`](apps/frontend/README.md): the Vue app: checks, generated types, the CSP.
- [`apps/shared/README.md`](apps/shared/README.md): settings, logs, metrics, health checks and messages of every service.
- [`apps/kitchen-worker/README.md`](apps/kitchen-worker/README.md),
  [`apps/dispatch-worker/README.md`](apps/dispatch-worker/README.md) and
  [`apps/payment-provider/README.md`](apps/payment-provider/README.md): the simulations.
- [`apps/loadgen/README.md`](apps/loadgen/README.md): the simulated customers and their profiles.
- [`docs/incidents/`](docs/incidents/README.md): failures on purpose, each with its real cause, its alerts and measured numbers.
- [`apps/alerts/`](apps/alerts/README.md) and [`docs/runbooks/`](docs/runbooks/README.md): the alert rules, and what to do for each.
- [`apps/releases/`](apps/releases/README.md): a release of the API that is bad on purpose, as a patch and an image of its own.
- [`apps/catalog/`](apps/catalog/README.md): who calls whom, who owns what, and the SLOs, for programs.
- [`dataset/`](dataset/README.md): the same failures as files, for testing a program that looks for causes.
- [`docs/before-the-platform.md`](docs/before-the-platform.md): everything the platform has to provide.
- [`apps/db/README.md`](apps/db/README.md): the roles, the setup SQL, the schemas, new migrations.
- [`docs/project-brief.md`](docs/project-brief.md): the brief the project started from.
- [`docs/project-notes.md`](docs/project-notes.md): what was built, why, and how, phase by phase.
- [`docs/project-questions.md`](docs/project-questions.md): check questions about each phase.
- [`docs/claude-code-log.md`](docs/claude-code-log.md): the honest log of the work with Claude Code.

## License

[MIT](LICENSE)
