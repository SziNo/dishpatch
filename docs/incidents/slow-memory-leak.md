# A slow memory leak

**Level:** medium. Nothing changes quickly, so there is no moment at which it began.

## Trigger

- Fault: `{ "memory.leak": { "enabled": true, "perMinute": 36 } }` (so many megabytes more in each minute)
- Load: `steady`
- Locally: `scripts/incident.py memory.leak:'{"perMinute":36}' --alerts --seconds 90 660 90`

## Symptoms

- Nobody notices anything: the answers are as quick as ever.
- The memory of `api` is a straight line that goes up, also when the load stays the same.
- No log line, no slow trace.

## Alerts

**1 alert from 1 service, 1 incident.**

| Alert        | Service         | How many | Where | First after | Cause or symptom |
| ------------ | --------------- | -------- | ----- | ----------- | ---------------- |
| `MemoryHigh` | `dishpatch-api` | 1        |       | 205 s       | **cause**        |

## Measured

One run of the dataset (`dataset/run.py --seed 1 slow-memory-leak`):

- memory of `api`: 312 MB before, 417 MB when four minutes were over, 743 MB at the end
- 36 MB more in each minute, with the same number of requests

## The real cause, and the chain

1. The process keeps a little more memory every minute.
2. After some minutes it is above 400 MB, and the alert fires. **The leak began long before the alert.**
3. Without help the container reaches its limit and is killed. Then everything looks well again, and the line starts from below.

## Diagnosis

**A good one says:** a memory leak in `api`, and it began where the line leaves the flat part, not where the alert fired.

**A tempting wrong one says:**

- "It began when the alert fired." That is only when the line crossed the limit.
- "More traffic needs more memory." The number of requests did not change.
- "The restart repaired it." It only starts again.

## The fix

Switch the fault off; in real life: restart the API, then compare two memory dumps to find what grows. Check that the line stays flat.
