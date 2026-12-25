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
