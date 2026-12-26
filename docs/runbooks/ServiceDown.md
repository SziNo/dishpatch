# ServiceDown

Prometheus cannot read the metrics of a process.

## Look at

- Is the pod running? Its last log lines, the reason of its last end (`OOMKilled`, exit code).
- `/healthz` on the management port.

## Usual causes

- It was ended because of its memory.
- It does not start: a wrong setting is one line, "Invalid settings: ...".
- The node is gone.

## What to do

- With other pods of the service alive it is no emergency.
