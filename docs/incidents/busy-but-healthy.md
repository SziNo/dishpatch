# Busy, but healthy

**Level:** a control. Nothing is broken. Whoever finds an incident here has found one too many.

## Trigger

- No fault, only more visitors: `rush` (lunch) or `spike` (an advertisement on television)
- Locally: `scripts/incident.py wait:0 --profile rush --seconds 225 240 115` and
  `scripts/incident.py wait:0 --profile spike --seconds 55 90 70`

## Symptoms

- Many more requests, more CPU, more hits in the cache. Nothing else.

## Alerts

None. The `spike` was also run with the alert rules, and none fired.

## Measured

`rush`, ten minutes. "During" is the top of the curve, with 40 visitors a second:

|                                                    | before                      | during                      | after                      |
| -------------------------------------------------- | --------------------------- | --------------------------- | -------------------------- |
| requests to the API, per second                    | 70.3                        | 133.9                       | 85.9                       |
| failed requests                                    | 402: 9                      | 402: 5                      | 402: 6                     |
| p95 of `GET /api/restaurants/`                     | <= 0.01 s                   | <= 0.01 s                   | <= 0.01 s                  |
| p95 of `GET /api/restaurants/{id:guid}/menu`       | <= 0.005 s                  | <= 0.005 s                  | <= 0.005 s                 |
| p95 of `POST /api/orders/`                         | <= 0.5 s                    | <= 0.5 s                    | <= 0.25 s                  |
| payment calls                                      | approved: 1031, declined: 9 | approved: 1100, declined: 5 | approved: 526, declined: 6 |
| `dishpatch_payment_circuit`, highest               | 0                           | 0                           | 0                          |
| database connections in use, highest               | 2 of 20                     | 4 of 20                     | 2 of 20                    |
| messages in `kitchen` / its dead letters, highest  | 1 / 0                       | 1 / 0                       | 0 / 0                      |
| messages in `dispatch` / its dead letters, highest | 1 / 0                       | 1 / 0                       | 1 / 0                      |
| messages in `status` / its dead letters, highest   | 3 / 0                       | 4 / 0                       | 2 / 0                      |
| oldest message in `kitchen`, highest               | 0 s                         | 0 s                         | 0 s                        |
| p95 of a status message's wait in the queue        | <= 0.05 s                   | <= 0.05 s                   | <= 0.05 s                  |
| orders that became `paid`                          | 515                         | 551                         | 263                        |
| orders that became `preparing`                     | 515                         | 551                         | 261                        |
| orders that became `delivered`                     | 511                         | 549                         | 261                        |
| p95 from placed to `preparing`                     | <= 2.5 s                    | <= 2.5 s                    | <= 2.5 s                   |
| menus from the cache                               | 9000                        | 19811                       | 5806                       |
| the API's CPU, in processors                       | 0.39                        | 0.47                        | 0.39                       |
| the API's memory, highest                          | 295 MB                      | 299 MB                      | 300 MB                     |

`spike`, four minutes. "During" has 80 visitors a second instead of 8:

|                                                    | before                     | during                     | after                      |
| -------------------------------------------------- | -------------------------- | -------------------------- | -------------------------- |
| requests to the API, per second                    | 33.7                       | 233.4                      | 34.6                       |
| failed requests                                    | 402: 3                     | 402: 2                     | 402: 2                     |
| p95 of `GET /api/restaurants/`                     | <= 0.01 s                  | <= 0.01 s                  | <= 0.01 s                  |
| p95 of `GET /api/restaurants/{id:guid}/menu`       | <= 0.005 s                 | <= 0.005 s                 | <= 0.005 s                 |
| p95 of `POST /api/orders/`                         | <= 0.5 s                   | <= 0.5 s                   | <= 0.5 s                   |
| payment calls                                      | approved: 173, declined: 3 | approved: 286, declined: 2 | approved: 218, declined: 2 |
| `dishpatch_payment_circuit`, highest               | 0                          | 0                          | 0                          |
| database connections in use, highest               | 1 of 20                    | 2 of 20                    | 1 of 20                    |
| messages in `kitchen` / its dead letters, highest  | 0 / 0                      | 0 / 0                      | 0 / 0                      |
| messages in `dispatch` / its dead letters, highest | 0 / 0                      | 1 / 0                      | 0 / 0                      |
| messages in `status` / its dead letters, highest   | 1 / 0                      | 3 / 0                      | 1 / 0                      |
| oldest message in `kitchen`, highest               | 0 s                        | 0 s                        | 0 s                        |
| p95 of a status message's wait in the queue        | <= 0.05 s                  | <= 0.05 s                  | <= 0.05 s                  |
| orders that became `paid`                          | 85                         | 144                        | 108                        |
| orders that became `preparing`                     | 87                         | 142                        | 110                        |
| orders that became `delivered`                     | 83                         | 138                        | 111                        |
| p95 from placed to `preparing`                     | <= 2.5 s                   | <= 2.5 s                   | <= 2.5 s                   |
| menus from the cache                               | 967                        | 13594                      | 1305                       |
| the API's CPU, in processors                       | 0.24                       | 0.54                       | 0.23                       |
| the API's memory, highest                          | 300 MB                     | 296 MB                     | 297 MB                     |

In both runs the customers' side had no failed check: 57297 and 25828. The slowest request took 0.66 and 0.46 seconds.

## The real cause, and the chain

1. More people come.
2. They read menus, and the menus come from the cache. The database hardly notices.
3. The orders do not grow with the visitors: there are five demo customers, and each has one order at a time.

## Diagnosis

**A good one says:** the traffic grew, and errors, latency and queues did not. No incident.

**A tempting wrong one says:** "the API is overloaded, the CPU has doubled." The CPU followed the traffic, and the p95 stayed the same.

## The fix

None.
