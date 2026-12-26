# MessagesFailing

More than 5% of the tries to handle a message fail. A message has five tries, with waits of 5, 10, 20 and 40 seconds.

## Look at

- Logs: "Message ... failed, attempt N", and the exception.
- Do the failing messages have something in common (one dish, one restaurant)? Or do they all come from one pod?

## Usual causes

- One kind of message that the code cannot handle.
- A dependency that is away.
- One bad pod.

## What to do

- Within about 75 seconds the first ones become dead letters. If the cause is a change, take it back before that.
