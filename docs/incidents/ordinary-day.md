# An ordinary day

**Level:** a control. Nothing is broken. Whoever finds an incident here has found one too many.

## Trigger

- No fault. The profile `day`: a quiet morning, lunch, a calm afternoon, dinner, the evening. One day lasts 24 minutes here, so an hour is one minute.
- Locally: `dataset/run.py --seed 1 ordinary-day`

## Symptoms

- The traffic grows to five times as much, and falls again, twice. Every other line follows it.

## Alerts

None. The times without many requests are in it on purpose: a share like "5% fail" is easily reached with few requests.

## Measured

One run, from eight in the morning to ten at night. Requests to the API in a second, in steps of half an hour:

19, 19, 22, 27, 39, 53, 70, **97**, 71, 56, 41, 27, 22, 19, 27, 30, 44, 61, 85, 104, 110, **125**, 90, 72, 53, 38

## The real cause, and the chain

People are hungry at noon and in the evening.

## Diagnosis

**A good one says:** no incident.

**A tempting wrong one says:** "The traffic has doubled in two minutes, and then half of it was lost." This happens every day at the same time.

## The fix

Nothing to do.
