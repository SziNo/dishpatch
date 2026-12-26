#!/usr/bin/env bash
# Starts the local stack from nothing, starts it again on the same data, and removes it. It has its
# own project name, so the data of the developer's stack is not touched; the ports are the same, so
# that stack must be stopped.
#
# Usage: scripts/compose-check.sh        (needs the images of scripts/build-images.sh and scripts/build-release.sh 0.2.0)
set -euo pipefail

apps=$(cd "$(dirname "$0")/.." && pwd)
compose=(docker compose --project-name dishpatch-check --file "$apps/compose.yaml")
[[ -n "${CI:-}" ]] || compose+=(--file "$apps/compose.limits.yaml") # a developer's machine has other work too
finish() {
  code=$?
  # Every failure shows the whole picture, also one that nobody thought of: a hidden cause cannot be repaired.
  if [[ "$code" != 0 ]]; then
    echo "----- the containers"
    "${compose[@]}" ps --all --format 'table {{.Service}}\t{{.Status}}' || true
    echo "----- their logs"
    "${compose[@]}" logs --no-color --timestamps || true
    echo "----- ${problem:-the check stopped with exit code $code}"
  fi
  docker rm --force dishpatch-check-prometheus >/dev/null 2>&1 || true
  "${compose[@]}" down --volumes --timeout 5 >/dev/null 2>&1 || true
}
trap finish EXIT

export DISHPATCH_SIMULATION_SPEED=20 # an order would need two minutes

# Apart from the start, and more than once: a registry that does not answer for a moment is not our mistake.
for try in 1 2 3; do
  "${compose[@]}" config --images | grep -v '^dishpatch-' | sort -u | xargs -n 1 docker pull --quiet >/dev/null && break
  [[ "$try" != 3 ]] || { echo "FAIL  the images of others cannot be downloaded"; exit 1; }
  sleep 10
done

for round in first second; do
  problem=$("${compose[@]}" up --detach --no-build --quiet-pull 2>&1 >/dev/null) || { echo "FAIL  the $round start"; exit 1; }
  problem=""
  curl -fsS --retry 30 --retry-delay 1 --retry-all-errors --max-time 3 -o /dev/null http://127.0.0.1:8081/readyz 2>/dev/null ||
    { echo "FAIL  /readyz after the $round start"; exit 1; }
  echo "PASS  the $round start: every step ended with 0, and /readyz answers 200"

  restaurant=$(curl -fsS --max-time 5 http://127.0.0.1:8080/api/restaurants | jq -r '.[0].id')
  for _ in 1 2; do curl -fsS --max-time 5 -o /dev/null "http://127.0.0.1:8080/api/restaurants/$restaurant/menu"; done
  if ! grep -q 'dishpatch_cache_operations_total{.*result="hit"' <<<"$(curl -fsS --max-time 5 http://127.0.0.1:8081/metrics)"; then
    echo "FAIL  the second menu did not come from Valkey"
    exit 1
  fi
  echo "PASS  the menu comes from the database, then from Valkey"

  # A token with a signature of nobody: 401 means that the API could read Keycloak's keys over the
  # inner network and refused the token; until Keycloak is up it is a 503.
  token="$(printf '{"alg":"RS256","kid":"x"}' | base64 | tr -d '=\n').$(printf '{"sub":"x"}' | base64 | tr -d '=\n').eA"
  status=503
  for _ in $(seq 90); do
    status=$(curl -s -o /dev/null -w '%{http_code}' --max-time 8 -H "Authorization: Bearer $token" http://127.0.0.1:8080/api/me || true)
    [[ "$status" == 503 ]] || break
    sleep 1
  done
  issuer=$(curl -fsS --max-time 5 http://127.0.0.1:8180/realms/dishpatch/.well-known/openid-configuration | jq -r .issuer)
  configured=$(curl -fsS --max-time 5 http://127.0.0.1:8080/api/config | jq -r .oidc.issuer)
  if [[ "$status" != 401 || "$issuer" != "$configured" ]]; then
    echo "FAIL  sign-in: status $status, Keycloak's issuer $issuer, the API's $configured"
    exit 1
  fi
  echo "PASS  the API reads Keycloak's keys, and both name the same issuer"

  # One real order: the sign-in, the cart, the payment.
  api() { curl -sS --max-time 10 -H "Authorization: Bearer $token" -H 'Content-Type: application/json' "$@"; }
  token=$("$(dirname "$0")/sign-in.sh" customer-1)
  restaurant=$(curl -fsS --max-time 5 http://127.0.0.1:8080/api/restaurants | jq -r '[.[] | select(.open)][0].id')
  dish=$(curl -fsS --max-time 5 "http://127.0.0.1:8080/api/restaurants/$restaurant/menu" | jq -r '.categories[0].dishes[0].id')
  api -X DELETE http://127.0.0.1:8080/api/cart >/dev/null # the load may have ended in the middle of an order
  total=$(api -X PUT "http://127.0.0.1:8080/api/cart/items/$dish" -d '{"quantity":2}' | jq .totalCents)
  order=$(api http://127.0.0.1:8080/api/orders -d "{\"checkoutId\":\"$(cat /proc/sys/kernel/random/uuid)\",
    \"expectedTotalCents\":$total,\"deliveryAddress\":\"Example Street 1\",\"note\":\"\",\"card\":\"Valid\"}")
  if [[ "$(jq -r .status <<<"$order")" != Paid ]]; then
    echo "FAIL  the order: $order"
    exit 1
  fi
  echo "PASS  customer-1 signed in, ordered and paid"

  # The outbox, the queues and the workers, each as its own container and database role.
  id=$(jq -r .id <<<"$order")
  for _ in $(seq 60); do
    order=$(api "http://127.0.0.1:8080/api/orders/$id")
    [[ "$(jq -r .status <<<"$order")" == Delivered ]] && break
    sleep 0.5
  done
  steps=$(jq -r '[.timeline[].status] | join(" ")' <<<"$order")
  if [[ "$steps" != "Placed Paid Accepted Preparing Ready PickedUp OnTheWay Delivered" ]]; then
    echo "FAIL  the order's steps: $steps"
    exit 1
  fi
  echo "PASS  the order went through the kitchen to the door: $steps"

  # The simulated customers: this profile ends with an error if anything goes wrong, or if nobody hears a live message.
  if [[ "$round" == first ]]; then
    load=$(DISHPATCH_LOAD_PROFILE=smoke DISHPATCH_LOAD_MINUTES=0.4 "${compose[@]}" run --rm loadgen 2>&1) ||
      { echo "$load"; echo "FAIL  the load generator"; exit 1; }
    echo "PASS  the load generator: $(grep -E 'orders_placed\.' <<<"$load" | tr -s ' .')"

    # The alert rules, against the metrics that these containers really give. Only Prometheus, in the version and with the files of
    # compose.observability.yaml, because its whole image is almost 4 GB.
    docker run --detach --rm --name dishpatch-check-prometheus --network dishpatch-check_default --publish 127.0.0.1:9090:9090 \
      --volume "$apps/observability/prometheus.yaml:/etc/prometheus/prometheus.yml:ro" --volume "$apps/alerts:/alerts:ro" \
      "prom/prometheus:v3.17.0@sha256:a6f2ddb4d32d78318cb4b13444db5bc15121785be19b74599ae1067a9a20761c" >/dev/null
    "$apps/scripts/check-alerts.py" || { echo "FAIL  the alert rules"; exit 1; }
    docker rm --force dishpatch-check-prometheus >/dev/null

    # The accounting's job, for one day: on this new database it finds only the orders of this check.
    report=$("${compose[@]}" run --rm --no-deps --env DISHPATCH_REPORT_DAYS=1 sales-report 2>/dev/null) || { echo "$report"; echo "FAIL  the sales report"; exit 1; }
    grep -q '"message":"Sales report finished' <<<"$report" || { echo "$report"; echo "FAIL  the sales report has no end"; exit 1; }
    echo "PASS  the sales report runs to its end"

    # The release that is slow on purpose: it still fits this code, starts on the same database, and says who it is.
    DISHPATCH_API_TAG=0.2.0 "${compose[@]}" up --detach --no-build --no-deps api >/dev/null 2>&1 || { echo "FAIL  release 0.2.0 does not start"; exit 1; }
    curl -fsS --retry 30 --retry-delay 1 --retry-all-errors --max-time 3 -o /dev/null http://127.0.0.1:8081/readyz 2>/dev/null
    release=$(curl -fsS --max-time 5 http://127.0.0.1:8080/api/version | jq -r .version)
    popular=$(curl -fsS --max-time 10 http://127.0.0.1:8080/api/restaurants | jq '[.[] | select(.popularDish)] | length')
    [[ "$release" == 0.2.0 && "$popular" -ge 1 ]] || { echo "FAIL  release 0.2.0: version $release, $popular popular dishes"; exit 1; }
    echo "PASS  release 0.2.0 runs, and has its new feature"
  fi
  "${compose[@]}" down --timeout 10 >/dev/null 2>&1 # the volume stays
done
