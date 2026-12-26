# A password that changed under a running service

**Level:** hard. It starts long before anybody notices, and it comes and goes.

## Trigger

1. Change the password of the role `dishpatch_api`: in Secrets Manager, and in the database (run `setup.sql` again with the new one).
2. **Do not restart the pods.** They read the password once, at their start.
3. Wait for more traffic, or make some: a new connection is needed.

Load: `steady`, then `spike`. To end it: restart the deployment, and it reads the new password.

## Symptoms

- At first nothing. PostgreSQL checks a password only when a connection is opened, and the open ones go on.
- Then only the requests that need a **new** connection fail, with 500. The others are as quick as ever.
- The status messages stay in the queue: ten are handled at once, and that needs more connections than are open.
- **`/readyz` is green all the time**: its `SELECT 1` gets one of the old connections. Kubernetes does nothing.
- The log has `28P01: password authentication failed`, and the pair "A dependency does not answer" / "The dependency answers again" every few seconds.
- A pod that starts after the change is healthy, because it has the new password. After a scale-out some pods fail and others do not.

## Alerts

As on the local stack. **4 alerts from 1 service, 1 incident.**

| Alert               | Where               | First after | Cause or symptom |
| ------------------- | ------------------- | ----------- | ---------------- |
| `QueueReaderPaused` | `status`            | 100 s       | **cause**        |
| `QueueBacklog`      | `status`            | 135 s       | symptom          |
| `ApiErrorRateHigh`  | `/api/restaurants/` | 140 s       | **cause**        |
| `QueueMessagesOld`  | `status`            | 150 s       | symptom          |

Two alerts are equally near to the cause: both come from connections that were refused.

## Measured

One run on the local stack: `ALTER ROLE dishpatch_api PASSWORD ...` under the profile `steady`, after 73 seconds 160 more requests for the restaurant list, 40 at a time, and after 194 seconds the old password again.

|                                | before | 0 to 73 s | 73 to 193 s | the old password again |
| ------------------------------ | ------ | --------- | ----------- | ---------------------- |
| requests with 500              | 0      | 1         | 55          | 0                      |
| messages in `status`, highest  | 0      | 35        | 504         | 504, then falling      |
| messages in its dead letters   | 0      | 0         | 0           | 0                      |
| orders that became `delivered` | 44     | 51        | 24          | 135                    |
| open connections of the API    |        | 3         | 3           |                        |
| `/readyz`                      |        | 200       | 200         | 200                    |

No message was lost: a refused password counts as a dependency that is away.

## Diagnosis

**A good one says:** the password of `dishpatch_api` was changed at that time, and the running pods still use the old one. **Restart them**, one after the other. In the format: `dishpatch-api`, `bad_configuration`, `restart`.

**A tempting wrong one says:**

- "The database has a problem." It answers all the others, the kitchen and the dispatch worker too.
- "The pool is exhausted." At most 6 of 20 connections were in use.
- "It has repaired itself", in one of the quiet moments.
- "Nothing changed, there was no deploy." The change was in the secret store. Its change log must be a part of the change feed, without the values.
