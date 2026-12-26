#!/usr/bin/env bash
# One order, seen in all three places: its trace in Tempo with a span of every service, its log lines in Loki with the
# same trace id, and the services' metrics in Prometheus. It has its own project name, so the data of the developer's stack is
# not touched; the ports are the same, so that stack must be stopped.
#
# Usage: scripts/observability-check.sh        (needs the images of scripts/build-images.sh)
set -euo pipefail

here=$(dirname "$0")
compose=(docker compose --project-name dishpatch-observed --file "$here/../compose.yaml" --file "$here/../compose.observability.yaml")
if [[ -z "${CI:-}" ]]; then # a developer's machine has other work too
  compose+=(--file "$here/../compose.limits.yaml")
  export DISHPATCH_OBSERVABILITY_CPUS=2
fi
trap '"${compose[@]}" down --volumes --timeout 5 >/dev/null 2>&1 || true' EXIT
failed() { "${compose[@]}" logs --no-color --tail 40; echo "FAIL  $1"; exit 1; }
# Tries a command until it prints something else than an empty line.
until_there() { for _ in $(seq 60); do [[ -n "$("$@" 2>/dev/null)" ]] && return; sleep 1; done; return 1; }

export DISHPATCH_SIMULATION_SPEED=20
"${compose[@]}" up --detach --no-build --quiet-pull --wait >/dev/null 2>&1 || failed "the start"
curl -fsS --retry 60 --retry-delay 1 --retry-all-errors --max-time 3 -o /dev/null http://127.0.0.1:8180/realms/dishpatch 2>/dev/null ||
  failed "Keycloak"

# The trace id is ours, so we know what to look for.
trace=$(openssl rand -hex 16)
token=$("$here/sign-in.sh" customer-1)
api() { curl -fsS --max-time 10 -H "Authorization: Bearer $token" -H 'Content-Type: application/json' "$@"; }
base=http://127.0.0.1:8080/api
restaurant=$(curl -fsS --max-time 5 "$base/restaurants" | jq -r '[.[] | select(.open)][0].id')
dish=$(curl -fsS --max-time 5 "$base/restaurants/$restaurant/menu" | jq -r '.categories[0].dishes[0].id')
total=$(api -X PUT "$base/cart/items/$dish" -d '{"quantity":1}' | jq .totalCents)
order=$(api "$base/orders" -H "traceparent: 00-$trace-00f067aa0ba902b7-01" -d "{\"checkoutId\":\"$(cat /proc/sys/kernel/random/uuid)\",
  \"expectedTotalCents\":$total,\"deliveryAddress\":\"Example Street 1\",\"note\":\"\",\"card\":\"Valid\"}" | jq -r .id)
delivered() { api "$base/orders/$order" | jq -r 'select(.status == "Delivered").status'; }
until_there delivered || failed "the order"

all='dishpatch-api dishpatch-dispatch-worker dishpatch-kitchen-worker dishpatch-payment-provider'
in_tempo() {
  [[ "$(curl -fsS --max-time 5 "http://127.0.0.1:3200/api/traces/$trace" |
    jq -r '[.batches[].resource.attributes[] | select(.key == "service.name").value.stringValue] | unique | join(" ")')" == "$all" ]] && echo yes
}
until_there in_tempo || failed "the trace in Tempo"

# Who calls whom: the pairs of services in the trace of this order must be the calls of the service catalog.
calls=$(jq -r '[.services[] | .name as $from | .calls[] | "\($from) \(.to)"] | sort | join("\n")' "$here/../catalog/services.json")
in_trace() {
  curl -fsS --max-time 5 "http://127.0.0.1:3200/api/traces/$trace" | jq -r '
    [.batches[] | (.resource.attributes[] | select(.key == "service.name").value.stringValue) as $service
      | .scopeSpans[].spans[] | {id: .spanId, parent: .parentSpanId, service: $service}] as $spans
    | ($spans | map({(.id): .service}) | add) as $of
    | [$spans[] | select(.parent and $of[.parent] and $of[.parent] != .service) | "\($of[.parent]) \(.service)"] | unique | join("\n")'
}
as_in_the_catalog() { [[ "$(in_trace)" == "$calls" ]] && echo yes; }
until_there as_in_the_catalog || { diff <(echo "$calls") <(in_trace); failed "the calls of the service catalog"; }
echo "PASS  Tempo: the services call each other as catalog/services.json says"
echo "PASS  Tempo: one trace with spans of $all"

in_loki() {
  local loki=http://127.0.0.1:3000/api/datasources/proxy/uid/loki/loki/api/v1/query_range
  [[ "$(curl -fsS --max-time 5 --get "$loki" --data-urlencode "query={service_name=~\"dishpatch-.+\"} | trace_id=\"$trace\"" --data limit=500 |
    jq -r '[.data.result[].stream.service_name] | unique | join(" ")')" == "$all" ]] && echo yes
}
until_there in_loki || failed "the log lines in Loki"
echo "PASS  Loki: log lines of the same trace from each of them"

in_prometheus() {
  [[ "$(curl -fsS --max-time 5 --get http://127.0.0.1:9090/api/v1/query --data-urlencode 'query=up{job=~"dishpatch-.+"} == 1' |
    jq -r '[.data.result[].metric.job] | unique | join(" ")')" == "$all" ]] && echo yes
}
until_there in_prometheus || failed "the metrics in Prometheus"
echo "PASS  Prometheus: it reads the metrics of each of them"
