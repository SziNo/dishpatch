# Dishpatch.Shared

What every .NET service shares: the platform contract, in two calls.

```csharp
builder.AddDishpatchDefaults("dishpatch-api"); // settings, logs, telemetry, ports, errors
app.UseDishpatchDefaults();                    // the middleware; map the endpoints after it
```

A health check that `/readyz` should run gets the tag `ManagementPort.ReadyTag`.

## Settings

Only environment variables. An empty value counts as not set. Wrong values stop the start with exit code 1 and one log
line per problem; the line names the variable and never repeats its value.

| Variable                             | Default                         | Meaning                                                           |
| ------------------------------------ | ------------------------------- | ----------------------------------------------------------------- |
| `DISHPATCH_HTTP_PORT`                | `8080`                          | the public port                                                   |
| `DISHPATCH_MANAGEMENT_PORT`          | `8081`                          | health and metrics                                                |
| `DISHPATCH_LOG_LEVEL`                | `Information`                   | `Trace`, `Debug`, `Information`, `Warning`, `Error` or `Critical` |
| `DISHPATCH_SHUTDOWN_TIMEOUT_SECONDS` | `25`                            | how long running requests may take after SIGTERM                  |
| `DISHPATCH_TRUSTED_PROXIES`          | loopback and the private ranges | networks (CIDR, comma-separated) whose `X-Forwarded-For` counts   |
| `OTEL_EXPORTER_OTLP_ENDPOINT`        | not set: tracing is off         | where the traces go, for example `http://localhost:4317`          |

The OpenTelemetry SDK reads its other standard variables itself, for example `OTEL_EXPORTER_OTLP_PROTOCOL`
(`http/protobuf` or `grpc`) and `OTEL_TRACES_SAMPLER`.

## The management port

| Path       | Answer                                                          |
| ---------- | --------------------------------------------------------------- |
| `/healthz` | 200 while the process answers; it runs no check                 |
| `/readyz`  | 200, or 503 when a dependency the service needs does not answer |
| `/metrics` | Prometheus text format                                          |

These paths do not exist on the public port, and the API does not exist here. The connection's own port decides, not
the `Host` header, which a client can write.

## Logs

One JSON object per line on standard output. Every line has `timestamp`, `level` (`trace`, `debug`, `info`, `warn`,
`error`, `fatal`), `logger`, `service` and `message`; inside a request also `trace_id` and `span_id`; with an exception
also `exception`.

The request log (`logger` is `Dishpatch.RequestLog`) adds these fields. **Their names are a contract:**

| Field        | Meaning                                                                           |
| ------------ | --------------------------------------------------------------------------------- |
| `method`     | a known HTTP method, or `_OTHER`                                                  |
| `path`       | the route template, or `(unmatched)`                                              |
| `status`     | the status sent; 500 and above have the level `error`                             |
| `durationMs` | milliseconds, one decimal                                                         |
| `ip`         | the client, from `X-Forwarded-For` when the sender is trusted                     |
| `requestId`  | the caller's `X-Request-Id` if it is a UUID, or a new one; also a response header |
| `userId`     | the token's `sub`, or `null`                                                      |

Nothing a client typed goes into the request log or a server span: no raw path, query, user agent, host, or unknown
method. An AI reads them later, and such text could carry instructions. An exception's own text is logged, so code must
not put user input into an exception's message.

## Metrics

| Metric                                                     | Labels that matter                                               |
| ---------------------------------------------------------- | ---------------------------------------------------------------- |
| `http_server_request_duration_seconds` (histogram)         | `http_route`, `http_request_method`, `http_response_status_code` |
| `http_server_active_requests`                              | `http_request_method`                                            |
| `http_client_request_duration_seconds` (histogram)         | `server_address`, `http_response_status_code`                    |
| `kestrel_active_connections`                               |                                                                  |
| `dotnet_*` (GC, thread pool, memory, CPU, lock contention) |                                                                  |

Probes and scrapes do not count in the `http_server_*` metrics. A service's own meters are named `Dishpatch.<Something>`
and are exported without further setup.

## Behaviour

- **`HEAD`** on every `GET` route answers like `GET`, without a body.
- **Errors** are `application/problem+json` with `requestId` and `traceId`, in every environment.
- **SIGTERM:** no new connections, and the running requests are finished. The platform still needs a short `preStop`
  sleep: a pod can receive new requests for a moment after SIGTERM, until every proxy knows that it is going away.
