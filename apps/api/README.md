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

| Endpoint                                      | Who       | Answer                                                           |
| --------------------------------------------- | --------- | ---------------------------------------------------------------- |
| `GET /api/version`                            | everyone  | the version and the commit                                       |
| `GET /api/config`                             | everyone  | how the frontend signs in: issuer, client id, scope              |
| `GET /api/restaurants`                        | everyone  | all restaurants, with `open` (takes orders at this moment)       |
| `GET /api/restaurants/{id}`                   | everyone  | one of them                                                      |
| `GET /api/restaurants/{id}/menu`              | everyone  | categories and dishes; prices in cents                           |
| `GET /api/me`                                 | signed in | id, name, roles, and the restaurant of a member of staff         |
| `GET /api/board`                              | staff     | the user's own restaurant; 403 without one                       |
| `GET /api/admin/users?page=&pageSize=`        | admin     | the people who have signed in                                    |
| `PUT /api/admin/users/{id}/restaurant`        | admin     | `{"restaurantId": "..."}`, or `null` to take the person off; 204 |
| `POST /api/admin/restaurants`                 | admin     | 201 with the id                                                  |
| `GET`, `PUT /api/admin/restaurants/{id}`      | admin     | everything on it, with the opening hours; `PUT` replaces all     |
| `POST /api/admin/restaurants/{id}/categories` | admin     | 201 with the id                                                  |
| `PUT`, `DELETE /api/admin/categories/{id}`    | admin     | 204; 409 when a category to delete has dishes                    |
| `POST /api/admin/categories/{id}/dishes`      | admin     | 201 with the id                                                  |
| `PUT`, `DELETE /api/admin/dishes/{id}`        | admin     | 204                                                              |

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

## The menu cache

| Variable                       | Default           | Meaning                                                           |
| ------------------------------ | ----------------- | ----------------------------------------------------------------- |
| `DISHPATCH_CACHE_HOST`         | required          | Valkey's host                                                     |
| `DISHPATCH_CACHE_PORT`         | `6379`            |                                                                   |
| `DISHPATCH_CACHE_TLS`          | `VerifyFull`      | or `Disable`, for local use                                       |
| `DISHPATCH_CACHE_PASSWORD`     | not set           | the auth token of ElastiCache                                     |
| `DISHPATCH_CACHE_MENU_SECONDS` | `60`              | how long a menu may stay; a change by an admin removes it at once |
| `DISHPATCH_TIME_ZONE`          | `Europe/Budapest` | the zone of the opening hours                                     |

Without Valkey the menus come from the database. The metric is `dishpatch_cache_operations_total`, with the labels
`operation` (`get`, `set`, `remove`) and `result` (`hit`, `miss`, `ok`, `error`).

An admin's change writes a line with the logger `Dishpatch.Audit`: the action, the id of what changed, and the admin's id.

## Readiness

`/readyz` needs the database: it runs `SELECT 1` on the service's own pool and answers within about 2 seconds, also when
the database hangs. The identity provider is not part of it: when it is away, the keys already read still work.
Neither is Valkey: the menus come from the database then.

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
  -e DISHPATCH_DB_PASSWORD=api-local-only -e DISHPATCH_AUTH_ISSUER=http://localhost:8180/realms/dishpatch \
  -e DISHPATCH_AUTH_AUDIENCE=dishpatch-api -e DISHPATCH_AUTH_CLIENT_ID=dishpatch-web \
  -e DISHPATCH_CACHE_HOST=valkey -e DISHPATCH_CACHE_TLS=Disable -e DISHPATCH_CACHE_PASSWORD=valkey-local-only
```

It runs as UID **1654** with a read-only root filesystem; only `/tmp` must be writable. It has no shell. Build arguments:
`GIT_COMMIT` (shown by `/api/version`) and `READY_TO_RUN` (`true`). The measurements are in the project notes.
