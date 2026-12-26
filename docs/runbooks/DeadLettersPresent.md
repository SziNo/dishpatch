# DeadLettersPresent

Messages were given up after five tries. **Each one is an order that stands still**, and nobody tries again.

## Look at

- Which queue, and since when? Look for "attempt 5" in the logs of its reader.
- The exception, and what the messages have in common.

## Usual causes

- See MessagesFailing.

## What to do

- First repair the cause. Then send the messages back with the SQS redrive: every handler can take a message twice.
- Until then these customers have paid and get nothing.
