# OutboxNotDraining

A service wrote a message to its outbox and cannot send it.

## Look at

- Logs of that service: "OutboxRelay failed".
- Can it reach SQS, and may it send to the queue?

## Usual causes

- SQS is away.
- A missing right (`sqs:SendMessage`) or a wrong queue URL.

## What to do

- Nothing is lost: the rows wait in the database and go out when SQS answers.
