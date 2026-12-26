# dishpatch-loadgen

Simulated customers, with [k6](https://k6.io). They use the system only as a browser does: the public API, the live connection, and
the identity provider's own sign-in form.

```bash
scripts/load.sh steady      # from apps/: the local stack with faults/faults.json, and ten minutes of load
scripts/load.sh rush 3      # the same shape in three minutes
```

## Who comes

| Who        | How many                                                             | What they do                                                                      |
| ---------- | -------------------------------------------------------------------- | --------------------------------------------------------------------------------- |
| visitors   | arrive at the profile's rate, also when the site is slow             | the restaurant list and two menus, without a sign-in                              |
| customers  | one for each name in `DISHPATCH_LOAD_CUSTOMERS`, one order at a time | choose a dish, fill the cart, pay, look at the order; 2% of the cards are refused |
| open pages | the profile's number of live connections                             | listen for changes; each connection lives for at most a minute                    |

A cart belongs to one customer, so a customer never orders twice at the same time. **More orders need more customers**, not a
bigger rate.

## Profiles

| Profile  | Minutes | Visitors per second           | For                                                   |
| -------- | ------- | ----------------------------- | ----------------------------------------------------- |
| `smoke`  | 0.5     | 2                             | does everything work; the only one that can fail (99) |
| `steady` | 10      | 5                             | the background for most incidents                     |
| `rush`   | 10      | 5, slowly up to 40, and down  | lunch                                                 |
| `spike`  | 4       | 8, suddenly 80, suddenly down | an advertisement on television                        |
| `day`    | 60      | from 1 to 40, by the hour     | an ordinary day, or many of them                      |

**`day`** is a whole day in an hour: one or two visitors a second at night, 30 at lunch, 40 at dinner, and the customers order less often when it is quiet. When the load lasts longer than
a day, the next day follows, so it can run for weeks:

```bash
DISHPATCH_LOAD_DAY_MINUTES=1440 scripts/load.sh day 43200     # real days, for 30 days
```

## Settings

| Variable                        | Default                           | Meaning                                                                         |
| ------------------------------- | --------------------------------- | ------------------------------------------------------------------------------- |
| `DISHPATCH_LOAD_URL`            | `http://localhost:8080`           | the address in front of the API                                                 |
| `DISHPATCH_LOAD_PROFILE`        | `smoke`                           | the profile                                                                     |
| `DISHPATCH_LOAD_MINUTES`        | the profile's                     | makes it shorter or longer, with the same shape                                 |
| `DISHPATCH_LOAD_FACTOR`         | `1`                               | that many times the visitors of the profile, from 0.2 to 3                      |
| `DISHPATCH_LOAD_DAY_MINUTES`    | `60`                              | only for `day`: how long a day lasts, from 5 to 1440                            |
| `DISHPATCH_LOAD_START_HOUR`     | `0`                               | only for `day`: the hour it begins with, from 0 to 23                           |
| `DISHPATCH_LOAD_CUSTOMERS`      | `customer-1` to `customer-5`      | the demo users that order, comma-separated                                      |
| `DISHPATCH_LOAD_PASSWORD`       | `dishpatch`                       | their password; on the platform it comes from a secret                          |
| `DISHPATCH_LOAD_REDIRECT_URL`   | `http://localhost:5173/signed-in` | an address that the identity provider accepts after the sign-in                 |
| `DISHPATCH_LOAD_FAVOURITE_DISH` |                                   | the id of a dish that one order in five is for (for the fault `kitchen.poison`) |

**The simulation is faster under load.** `load.env` sets the local stack to five times the normal speed, and a restaurant's staff
have 10 seconds to accept an order instead of 120. Otherwise every scenario would wait for minutes. The platform sets
`DISHPATCH_SIMULATION_SPEED` and `DISHPATCH_STAFF_WAIT_SECONDS` the same way.

The image runs as UID 1654 with a read-only root filesystem, and sends no usage data to the makers of k6.
