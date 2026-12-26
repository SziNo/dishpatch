# LiveConnectionsUnstable

The live connections of the browsers end after less than half a minute. The pages open them again, and ask every few seconds in between.

## Look at

- `signalr_server_active_connections` per pod: does it go up and down together with starts of pods?
- The path in front of the API: timeouts of the gateway and of CloudFront for WebSockets.
- Do the connections end at one pod or at all of them?

## Usual causes

- Pods that restart.
- A timeout in the gateway that is shorter than the ping of 15 seconds.
- A new version that ends connections.

## What to do

- Customers lose no data, because the page asks for the order again. Repair it without a hurry, but watch the load of the reconnects.
