# dishpatch-api

The REST API under `/api`. So far it has only the version endpoint; the settings, logs, metrics and health checks come
from [`Dishpatch.Shared`](../shared/README.md), the database settings from [`db/`](../db/README.md).

## Commands

| Command     | What it does                                                |
| ----------- | ----------------------------------------------------------- |
| (none)      | the API                                                     |
| `migrate`   | applies the missing migrations                              |
| `seed-demo` | writes the demo data; does nothing when it is already there |

A command signs in as the owner role, waits for another running command, and ends with 0 (done), 1 (failed) or 2 (no such
command).

## Endpoints

| Endpoint           | Answer                                   |
| ------------------ | ---------------------------------------- |
| `GET /api/version` | `{"version":"0.1.0","commit":"abc1234"}` |

`/readyz` needs the database: it runs `SELECT 1` on the service's own pool and answers within about 2 seconds, also when
the database hangs.

## Run and test

From `apps/`, with the .NET SDK named in `global.json`:

```bash
docker compose up --build --detach                # the whole stack
dotnet test --solution Dishpatch.slnx             # every test; needs Docker
dotnet format Dishpatch.slnx                      # the code style
```

After a package change, `dotnet restore Dishpatch.slnx` updates the `packages.lock.json` files. Commit them: CI
restores in locked mode.

## The image

```bash
docker build -f api/Dockerfile -t dishpatch-api:local .            # the context is apps/
scripts/smoke-test.sh dishpatch-api:local dishpatch-api
scripts/compose-check.sh                                           # the local stack must be stopped

docker compose up --detach && docker compose stop api              # a database to measure with
scripts/measure-startup.sh dishpatch-api:local 7 1 --network dishpatch_default \
  -e DISHPATCH_DB_HOST=postgres -e DISHPATCH_DB_NAME=dishpatch -e DISHPATCH_DB_TLS=Disable \
  -e DISHPATCH_DB_PASSWORD=api-local-only
```

It runs as UID **1654** with a read-only root filesystem; only `/tmp` must be writable. It has no shell. Build arguments:
`GIT_COMMIT` (shown by `/api/version`) and `READY_TO_RUN` (`true`). The measurements are in the project notes.
