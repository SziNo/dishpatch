# CLAUDE.md

Standing rules for every session. The full brief is `docs/project-brief.md`; the decisions made since then are in
`docs/project-notes.md`. A later word from Szino wins over both.

## Language

- Talk to Szino in **Hungarian**.
- Everything in the repository (code, comments, docs, commit messages, pull requests) is in **plain, simple English**.

## How you work

This replaces the "wait for my OK before every phase" and "stop after every phase" rules of the brief's section 2.

- **A0 is merged by Szino.** From **A1** on, work through the phases on your own: no approval is needed before a phase.
- **Start of a phase:** a new branch from an up-to-date `main`. The plan (files, order, decisions with the rejected
  alternatives) goes into the task list and into the pull request's description. Then build it.
- **Stop and ask only when the decision is Szino's:** a paid service, a change of scope, a change of the brief,
  something hard to undo. Everywhere else follow best practice and write the reason in the notes.
- **When unsure:** write the question in the pull request and carry on with the sensible default.
- **Never hand the turn back while a measurement or a long command runs in the background**: nothing wakes the session up when it
  ends. Wait in the same turn (look at its state every few minutes, with `sleep` in between), then go on. Stop only when the
  decision is Szino's, or at the end of a phase if Szino asked for that.
- **Repeating a test to find a rare failure always has a limit and pauses:** at most 15 runs or 20 minutes, whichever comes first, 20 seconds of rest between two runs, and never
  more than one at a time. No failure in these runs after the repair is proof enough. The number of runs goes into the notes.
- **End of a phase:**
  1. every check has run, each exit code is 0, and "all green" is stated;
  2. the docs are updated;
  3. the pull request is open;
  4. turn on auto-merge: `gh pr merge <number> --squash --auto --delete-branch`. It merges only after the CI and the
     ruleset are green, and never goes around them;
  5. wait until it is merged: `gh pr checks <number> --watch`, then `gh pr view <number> --json state`;
  6. update `main`, open a new branch, start the next phase.
- **The one exception: A1.** Open A1's pull request, make its CI checks required in the ruleset, then **stop before
  turning on auto-merge**. Szino checks the ruleset and the merge settings first, and says when to go on.
- **If the CI is red:** fix it on the same branch. If it is red a second time, or the cause is not your code (for
  example an external download), stop and write down what you saw.
- **Never:** a direct push to `main`, a force-push, going around the checks, a merge without auto-merge.
- **After every phase** write Szino a short summary in Hungarian: what was built, what was decided and why, what is
  still open. Szino also reads the pull requests afterwards.
- Small, reviewable pull requests: one phase, or part of one. The description says what, why, how it was checked, and
  what is left.
- Commits for this repository use `SziNo <91330415+SziNo@users.noreply.github.com>` (set in the local git config).

## Tool versions

- **.NET:** the SDK in `apps/global.json`, installed in `~/.dotnet`. A non-interactive shell does not find it: start with
  `export PATH=$HOME/.dotnet:$PATH`, and run `dotnet` from `apps/`.

## Checks before every pull request

| Area              | Checks                                                                                            |
| ----------------- | ------------------------------------------------------------------------------------------------- |
| backend           | `dotnet build` (warnings as errors, analyzers), `dotnet format --verify-no-changes`, unit tests   |
| integration       | Testcontainers: PostgreSQL 18, Valkey, the SQS emulator; the database and queue are never mocked  |
| frontend          | lint, `vue-tsc`, tests, production build                                                          |
| Docker            | every image builds, runs as a fixed non-root UID, read-only root filesystem, clean start and stop |
| workflows         | `actionlint`, `uvx zizmor`                                                                        |
| Markdown and YAML | `npx --yes prettier@3 --check`                                                                    |
| repository        | gitleaks over the whole history, `apps/` self-contained                                           |

- **On Szino's own machine the checks go easy on the CPU** (the CI stays as it is):
  - one step after the other, never at the same time: build, tests, images, each Compose start;
  - one test project at a time: `dotnet test --max-parallel-test-modules 1`;
  - the build and test programs get 6 of the 16 cores (`taskset --cpu-list 0-5`);
  - the check scripts add `apps/compose.limits.yaml` when `CI` is not set (Keycloak: 2 cores). Slower is fine.
- **Never pipe a check's output without `set -o pipefail`** (or save the exit code first).
- **Commit only after "all green"**: every check run, each exit code seen and stated as 0. A check that could not run
  is reported as "not run" with the reason, never as "passed".

## Documentation in every pull request

- `docs/project-notes.md`: what, why (with rejected alternatives), how (short code excerpts), results. Every phase
  ends with `### The code, with its comments`.
- `docs/project-questions.md`: check questions for Szino, answers under `<details>`, "**The trap**" where the first
  guess would be wrong.
- `docs/claude-code-log.md`: short and honest: done alone, unsure, corrected, went wrong.
- `README.md` and `apps/*/README.md` up to date. A count is updated in the same pull request, or not written.
- Every number (start time, memory, image size) comes from a run, with the command that produced it.

## Security (the repository is public)

- Never in git: `.env`, keys, credentials, tokens, real data. Only `*.example` files.
- No real account ids, ARNs, e-mail addresses or names. Use `123456789012`, `my-user`, `admin@example.com`,
  `203.0.113.10`, restaurants like "Example Bistro".
- Never read or print local credentials (`~/.aws`, `~/.config/gh`, tokens in the environment). No calls to real AWS.
- GitHub Actions: `permissions: {}` at the top, least privilege per job, actions pinned to a full commit SHA (version
  in a comment), `persist-credentials: false`, no `pull_request_target` with a checkout of the PR, no self-hosted
  runners.
- Dependencies pinned: NuGet with central package management and `packages.lock.json` (locked mode in CI),
  `package-lock.json` for npm.
- **Never log free text a user typed** (an order note, a review): an AI reads these logs later, and such text could
  carry instructions to it. Log ids, statuses and numbers.
- **The only exception:** the payment provider's error message, in the field `externalMessage` of its own, cut to a fixed length, without line breaks and
  control characters. The field's name says that this text cannot be trusted. No other text of a client or of another service.

## The platform contract (from the first commit)

- HTTP services on port **8080** (`api` under `/api`); `/healthz`, `/readyz`, `/metrics` on a separate **management
  port (8081)**. Workers have only the management port.
- `/healthz` never touches a dependency; `/readyz` checks what the service needs, documented per service.
- One image per service. `api` also runs `migrate` and `seed-demo`. Migrations never run at start.
- A fixed numeric non-root UID (**1654**, the .NET images' `app` user), **read-only root filesystem**, only `/tmp`
  writable.
- **JSON logs** on stdout, `trace_id` and `span_id` on every line written inside a trace. Request log fields, stable:
  `logger`, `method`, `path` (template), `status`, `durationMs`, `ip`, `requestId`, `userId` (an id only).
- Metric names are stable and documented; labels use **route templates**, never raw paths.
- Tracing is off without an OTLP endpoint, and nothing breaks.
- Graceful shutdown: `api` finishes its requests within 25 seconds after SIGTERM and closes SignalR connections
  cleanly; a worker stops receiving and finishes the message in hand.
- Configuration only from environment variables (and the fault file), validated at start with a clear error.
- Client IP from `X-Forwarded-For`, trusted only from configurable ranges (default: private ranges).
- Errors as `application/problem+json` (RFC 9457), never a stack trace.
- Stateless: safe to run 2-6 copies, nothing kept only in memory. Every queue consumer is idempotent.
- No static AWS keys: the SDK's default credential chain.
- Faults are switched from configuration only, never from an HTTP endpoint.

## Standing design rules

- Nothing in `apps/` depends on a file outside it: the platform repository copies the folder unchanged.
- **Five database roles:** the owner (migrations), `api`, `kitchen`, `dispatch`, and `report`, which only reads (Szino, 2026-12-27). Only `api` writes the orders; a worker
  writes only its own tables and reports a status change through the status queue.
- **The setup SQL** is tested with all five roles, as an administrator that has only `CREATEROLE` (not a superuser),
  run twice in a row, with a password change. The test also runs in CI (from A2).
- Application code records metrics only through .NET's `Meter` API, so the exporter can be replaced.
- Test metrics, security, trace propagation and faults through the real application host, not by calling a class.

## Part B: made for testing the AIOps platform

Dishpatch is the platform's only target for a good while. Part B comes after the brief's phases; the brief is not changed. The plan and the decisions:
`docs/project-notes.md`, "Part B".

- **Order:** B1 the consumer pauses on transient failures; B2 change events and the offline dataset; B3 the diagnosis format and the scorer; B4 a day's
  traffic and slow faults; B5 the service catalog and SLOs (Sloth); B6 prompt injection; B7 a bad release; B8 a noisy neighbour; B9 scenarios
  only for the platform. **The closing run of the whole dataset happens in any case**, also when B7 to B9 do not.
- **What gives the answer away goes to `hidden/`** in the dataset: the truth, `dishpatch_faults_active`, the fault log lines, the fault file's hash, the seed. An export
  with such a sign in its visible part is an error.
- **Against overfitting:** each run varies the scenario inside a range, from a fixed seed. About a quarter of the scenarios are `holdout`: nobody tunes the AI on them.
  The split is in one file, and the scorer reports both sets apart.
- The whole dataset stays on the developer's machine. The repository has the format's description and a small sample.
- **Only a message that cannot be handled may become a dead letter.** A dependency that is away pauses the consumer.
