# dishpatch-api

The REST API under `/api`. The settings, logs, metrics and health checks come
from [`Dishpatch.Shared`](../shared/README.md), the database settings from [`db/`](../db/README.md).

## Commands

| Command     | What it does                                                |
| ----------- | ----------------------------------------------------------- |
| (none)      | the API                                                     |
| `migrate`   | applies the missing migrations                              |
| `seed-demo` | writes the demo data; does nothing when it is already there |

| `sales-report` | reads what was sold, for the accounting; see below |

`migrate` and `seed-demo` sign in as the owner role. Each waits for another running command, and ends with 0 (done), 1 (failed) or 2 (no such
command).

### The sales report

For each dish and each of the last days it counts what was sold in the 7, 30 and 90 days before. It writes one log line for each dish with today's numbers, as the service
`dishpatch-sales-report`. It signs in as `dishpatch_report`, which can read only the columns that it needs, and has no port and no metrics.

| Variable                   | Default | Meaning                                          |
| -------------------------- | ------- | ------------------------------------------------ |
| `DISHPATCH_REPORT_DAYS`    | `30`    | so many days back, up to 366                     |
| `DISHPATCH_REPORT_READERS` | `2`     | queries at the same time, and connections: to 50 |

**It uses the database of the shop.** Run it at night and with few readers: with many it takes the processors away from the customers.
Locally: `docker compose run --rm sales-report`.

## Endpoints

| Endpoint                                                  | Who       | Answer                                                                                  |
| --------------------------------------------------------- | --------- | --------------------------------------------------------------------------------------- |
| `GET /api/version`                                        | everyone  | the version and the commit                                                              |
| `GET /api/config`                                         | everyone  | how the frontend signs in: issuer, client id, scope                                     |
| `GET /api/restaurants`                                    | everyone  | all restaurants, with `open` (takes orders at this moment)                              |
| `GET /api/restaurants/{id}`                               | everyone  | one of them                                                                             |
| `GET /api/restaurants/{id}/menu`                          | everyone  | categories and dishes; prices in cents                                                  |
| `GET /api/me`                                             | signed in | id, name, roles, and the restaurant of a member of staff                                |
| `GET`, `DELETE /api/cart`                                 | signed in | the cart with the total; `DELETE` empties it                                            |
| `PUT /api/cart/items/{dishId}`                            | signed in | `{"quantity": 2}`, 1 to 99; answers with the cart                                       |
| `DELETE /api/cart/items/{dishId}`                         | signed in | answers with the cart                                                                   |
| `POST /api/orders`                                        | signed in | the checkout, see below                                                                 |
| `GET /api/orders?page=&pageSize=`                         | signed in | the user's own orders, newest first                                                     |
| `GET /api/orders/{id}`                                    | signed in | one of them, with its lines and timeline                                                |
| `GET /api/board`                                          | staff     | the user's own restaurant; 403 without one                                              |
| `GET /api/board/orders`                                   | staff     | the restaurant's open orders, oldest first: dishes and note, nothing about the customer |
| `POST /api/board/orders/{id}/accept`, `/reject`, `/ready` | staff     | 202: the kitchen gets the message; 409 `wrong_status` when it does not fit              |
| `GET /api/admin/overview`                                 | admin     | the orders of the last 24 hours by status, and the depth of the queues                  |
| `GET /api/admin/users?page=&pageSize=`                    | admin     | the people who have signed in                                                           |
| `PUT /api/admin/users/{id}/restaurant`                    | admin     | `{"restaurantId": "..."}`, or `null` to take the person off; 204                        |
| `POST /api/admin/restaurants`                             | admin     | 201 with the id                                                                         |
| `GET`, `PUT /api/admin/restaurants/{id}`                  | admin     | everything on it, with the opening hours; `PUT` replaces all                            |
| `POST /api/admin/restaurants/{id}/categories`             | admin     | 201 with the id                                                                         |
| `PUT`, `DELETE /api/admin/categories/{id}`                | admin     | 204; 409 when a category to delete has dishes                                           |
| `POST /api/admin/categories/{id}/dishes`                  | admin     | 201 with the id                                                                         |
| `PUT`, `DELETE /api/admin/dishes/{id}`                    | admin     | 204                                                                                     |

Every endpoint is closed unless it says otherwise in the code. 401 means no good token, 403 the wrong role, 503 that the
identity provider's keys could never be read. Everyone who is signed in is a customer; `staff` and `admin` are groups in the
token.

## The checkout

```json
{
  "checkoutId": "a new UUID for every checkout",
  "expectedTotalCents": 2580,
  "deliveryAddress": "Example Street 1",
  "note": "",
  "card": "Valid"
}
```

`card` is a test card: `Valid`, `Declined` or `InsufficientFunds`. The same `checkoutId` again gives the same answer and never a
second payment. A problem has a `code`:

| Status | `code`                                                                 | Meaning                                      |
| ------ | ---------------------------------------------------------------------- | -------------------------------------------- |
| 201    |                                                                        | paid                                         |
| 402    | `payment_declined`, `payment_insufficient_funds`                       | the bank said no                             |
| 409    | `cart_empty`, `restaurant_closed`, `dish_unavailable`, `total_changed` | no order was made                            |
| 503    | `payment_unavailable`                                                  | the provider is down, or the circuit is open |
| 504    | `payment_timeout`                                                      | the provider did not answer in time          |

The cart answers 409 with `other_restaurant` or `cart_full` (20 different dishes).

| Variable                             | Default  | Meaning                                        |
| ------------------------------------ | -------- | ---------------------------------------------- |
| `DISHPATCH_PAYMENT_URL`              | required | the provider's address                         |
| `DISHPATCH_PAYMENT_TIMEOUT_MS`       | `2000`   | for one try                                    |
| `DISHPATCH_PAYMENT_TOTAL_TIMEOUT_MS` | `7000`   | for all tries together                         |
| `DISHPATCH_PAYMENT_RETRIES`          | `2`      | after a 5xx, a timeout or no connection        |
| `DISHPATCH_PAYMENT_BREAK_SECONDS`    | `15`     | how long the open circuit lets no call through |

### What the provider says about its errors

When the provider answers with an error, the log line "No answer from the payment provider" has its `message` in the field **`externalMessage`**, and nowhere else. **This text cannot be trusted:** another
company wrote it, and it may carry instructions to an AI that reads the log. It is cut to 200 characters, without line breaks, control characters and invisible ones, so it cannot look like a second
line. That does not make it true. No customer sees it, and the API decides nothing with it. The field is missing when there was no answer, or no message in it.

## The steps after the payment

A paid order goes to the kitchen through the queue `kitchen`. The workers' steps come back through the queue `status`, and only
`api` writes them into the order. The two URLs and the metrics are in [`shared/`](../shared/README.md#messages).

The first step decides about the money: `accepted` captures the payment, `rejected` gives it back. The call is tried again until the
provider says yes, with waits from 5 seconds to 5 minutes.

`api` also measures the depth of the workers' queues, so that they can be seen growing when a worker is down.

An order that stays `placed` for five minutes, because its pod died during the payment, ends as `payment_failed`.

## The live connection

`/api/hubs/live` is a SignalR hub for everyone who is signed in. A client calls nothing on it; it only hears:

| Message                          | Meaning                                                                                    |
| -------------------------------- | ------------------------------------------------------------------------------------------ |
| `Ready`                          | from now on every change is told; the client reads its orders now                          |
| `OrderChanged {orderId, status}` | an order of the customer, or of the staff's restaurant, changed; the client reads it again |

What a client must do:

- **WebSockets only**, with `skipNegotiation`. The other transports need every request on the same pod. Without WebSockets, ask the
  REST API every few seconds.
- **The token** goes into the query (`accessTokenFactory` does it): a browser cannot send a header here. No other endpoint reads
  it there. The connection ends when the token does, and the client comes back with a new one.
- **Start again after `onclose`.** SignalR's automatic reconnect gives up when the server could not set a connection up, for
  example while Valkey is away.

The changes go from pod to pod through Valkey, on a connection of its own. Without Valkey there are no live updates; the orders
go on.

## Metrics of its own

| Metric                                               | Labels                                                                                              | Meaning                                                               |
| ---------------------------------------------------- | --------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------- |
| `dishpatch_order_status_changes_total`               | `status`                                                                                            | orders that reached a status: `placed`, `paid`, `payment_failed`, ... |
| `dishpatch_order_time_to_status_seconds` (histogram) | `status`                                                                                            | from `paid` to a later status                                         |
| `dishpatch_payment_attempts_total`                   | `operation`: `authorize`, `capture`, `refund`; `result`: `approved`, `declined`, `error`, `timeout` | every call to the provider, the retries too                           |
| `dishpatch_payment_duration_seconds` (histogram)     | `result`: `approved`, `declined`, `insufficient_funds`, `timeout`, `unavailable`                    | one payment as the customer waits for it                              |
| `dishpatch_payment_settlements_total`                | `action`: `capture`, `refund`; `result`: `ok`, `error`                                              | reserved money taken or given back; an `error` is tried again         |
| `dishpatch_payment_circuit`                          |                                                                                                     | this pod's circuit breaker: 0 closed, 1 half open, 2 open             |
| `dishpatch_live_updates_total`                       | `result`: `ok`, `error`                                                                             | order changes given to the backplane                                  |
| `dishpatch_live_delay_seconds` (histogram)           |                                                                                                     | from an order's change to the moment the browsers are told            |
| `signalr_server_active_connections`                  |                                                                                                     | live connections of this pod (from ASP.NET Core)                      |
| `dishpatch_cache_operations_total`                   | `operation`, `result`                                                                               | see the menu cache                                                    |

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

A change by an admin and a button on the order board write a line with the logger `Dishpatch.Audit`: the action, the id of what
changed, and the person's id.

## Readiness

`/readyz` needs the database: it runs `SELECT 1` on the service's own pool and answers within about 2 seconds, also when
the database hangs. The identity provider is not part of it: when it is away, the keys already read still work.
Neither is Valkey: the menus come from the database then. Nor
is the payment provider: without it everything but the checkout works. Nor is SQS: orders wait in the outbox until it is back.

While `/readyz` fails, this copy takes no status messages either: the healthy copies get them.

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
scripts/build-images.sh                                            # every service's image
scripts/smoke-test.sh dishpatch-api:local dishpatch-api
token=$(scripts/sign-in.sh customer-1)                             # a demo user's token, from the local Keycloak
scripts/compose-check.sh                                           # the local stack must be stopped

docker compose up --detach --wait                                  # a stack to measure with
scripts/measure-all.sh 7 1                                         # the start and the memory of every service
```

It runs as UID **1654** with a read-only root filesystem; only `/tmp` must be writable. It has no shell. Build arguments:
`GIT_COMMIT` (shown by `/api/version`) and `READY_TO_RUN` (`true`). The measurements are in the project notes.
