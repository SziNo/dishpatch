# dishpatch-api

The REST API under `/api`. The settings, logs, metrics and health checks come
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

| Endpoint                               | Who       | Answer                                                           |
| -------------------------------------- | --------- | ---------------------------------------------------------------- |
| `GET /api/version`                     | everyone  | the version and the commit                                       |
| `GET /api/config`                      | everyone  | how the frontend signs in: issuer, client id, scope              |
| `GET /api/me`                          | signed in | id, name, roles, and the restaurant of a member of staff         |
| `GET /api/board`                       | staff     | the user's own restaurant; 403 without one                       |
| `GET /api/admin/users?page=&pageSize=` | admin     | the people who have signed in                                    |
| `PUT /api/admin/users/{id}/restaurant` | admin     | `{"restaurantId": "..."}`, or `null` to take the person off; 204 |

Every endpoint is closed unless it says otherwise in the code. 401 means no good token, 403 the wrong role, 503 that the
identity provider's keys could never be read. Everyone who is signed in is a customer; `staff` and `admin` are groups in the
token.

## Sign-in settings

| Variable                        | Default                                          | Keycloak (local)                         | Cognito                                                     |
| ------------------------------- | ------------------------------------------------ | ---------------------------------------- | ----------------------------------------------------------- |
| `DISHPATCH_AUTH_ISSUER`         | required                                         | `http://localhost:8180/realms/dishpatch` | `https://cognito-idp.<region>.amazonaws.com/<user pool id>` |
| `DISHPATCH_AUTH_AUDIENCE`       | required                                         | `dishpatch-api`                          | the app client's id                                         |
| `DISHPATCH_AUTH_AUDIENCE_CLAIM` | `aud`                                            | `aud`                                    | `client_id`                                                 |
| `DISHPATCH_AUTH_GROUPS_CLAIM`   | `groups`                                         | `groups`                                 | `cognito:groups`                                            |
| `DISHPATCH_AUTH_CLIENT_ID`      | required                                         | `dishpatch-web`                          | the app client's id                                         |
| `DISHPATCH_AUTH_SCOPE`          | `openid profile`                                 |                                          |                                                             |
| `DISHPATCH_AUTH_METADATA_URL`   | the issuer + `/.well-known/openid-configuration` | the address inside the Docker network    |                                                             |

The API takes **access tokens** only, signed with RS256.

The realm of the local Keycloak, `apps/keycloak/dishpatch-realm.json`, is made from the demo data. After a change there:

```bash
DISHPATCH_UPDATE_FILES=1 dotnet test --project api/tests/Dishpatch.Api.Tests --filter-method '*realm_file*'
```

## Readiness

`/readyz` needs the database: it runs `SELECT 1` on the service's own pool and answers within about 2 seconds, also when
the database hangs. The identity provider is not part of it: when it is away, the keys already read still work.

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
