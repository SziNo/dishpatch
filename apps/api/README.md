# dishpatch-api

The REST API under `/api`. So far it has only the version endpoint; the settings, logs, metrics and health checks come
from [`Dishpatch.Shared`](../shared/README.md).

## Endpoints

| Endpoint           | Answer                                   |
| ------------------ | ---------------------------------------- |
| `GET /api/version` | `{"version":"0.1.0","commit":"abc1234"}` |

`/readyz` needs nothing yet. The database is added to it in A2.

## Run and test

From `apps/`, with the .NET SDK named in `global.json`:

```bash
dotnet run --project api/src/Dishpatch.Api        # http://localhost:8080/api/version
dotnet test --solution Dishpatch.slnx             # every test
dotnet format Dishpatch.slnx                      # the code style
```

After a package change, `dotnet restore Dishpatch.slnx` updates the `packages.lock.json` files. Commit them: CI
restores in locked mode.

## The image

```bash
docker build -f api/Dockerfile -t dishpatch-api:local .            # the context is apps/
scripts/smoke-test.sh dishpatch-api:local dishpatch-api
scripts/measure-startup.sh dishpatch-api:local
```

It runs as UID **1654** with a read-only root filesystem; only `/tmp` must be writable. It has no shell. Build arguments:
`GIT_COMMIT` (shown by `/api/version`) and `READY_TO_RUN` (`true`). The measurements are in the project notes.
