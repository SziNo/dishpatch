#!/usr/bin/env bash
# Runs a built image the way the platform will: UID 1654, a read-only root filesystem, no
# capabilities, limited memory and CPU. Checks the ports, the logs, wrong settings and the shutdown.
# A service with a database gets a PostgreSQL that takes only TLS connections, set up by an
# administrator that is not a superuser, and connects with TLS=VerifyFull like on the platform. The
# API's Valkey takes only TLS connections with a password, like ElastiCache. SQS is the emulator.
#
# Usage: scripts/smoke-test.sh <image> <service-name> [expected-commit]
# Needs: docker, curl, jq, openssl; for a worker also dishpatch-api:local, which makes the tables.
set -euo pipefail

image=${1:?usage: smoke-test.sh <image> <service-name> [expected-commit]}
service=${2:?usage: smoke-test.sh <image> <service-name> [expected-commit]}
expected_commit=${3:-}
apps=$(cd "$(dirname "$0")/.." && pwd)
container="dishpatch-smoke-$$"
db="$container-db"
valkey="$container-valkey"
sqs="$container-sqs"
network="$container-net"
certs=$(mktemp -d)
cleanup() {
  docker rm -f -v "$container" "$db" "$valkey" "$sqs" >/dev/null 2>&1 || true
  docker network rm "$network" >/dev/null 2>&1 || true
  rm -rf "$certs"
}
trap cleanup EXIT

failures=0
check() { # check <description> <command...>
  local description=$1
  shift
  if "$@"; then
    echo "PASS  $description"
  else
    echo "FAIL  $description"
    failures=$((failures + 1))
  fi
}
# Counts the lines that are not JSON, or do not have the service's name.
not_ours() {
  jq -nR --arg service "$service" \
    '[inputs | select((try (fromjson | .service) catch null) != $service)] | length'
}
# The metrics page is up to 300 ms old (the exporter keeps its last answer), so one look right after the request is not enough.
cache_hit() {
  for _ in 1 2 3 4 5; do
    grep -q 'dishpatch_cache_operations_total{.*result="hit"' <<<"$(curl -fsS --max-time 5 "$management/metrics")" && return
    sleep 0.2
  done
  return 1
}
status() { curl -s -o /dev/null -w '%{http_code}' --max-time 5 "$@" || true; }

hardened=(--read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges --memory 256m --cpus 1)
docker network create "$network" >/dev/null
settings=() # what the service needs to start

start_database() {
  local image role
  image=$(sed -n 's/^ *image: *\(postgres:[^ ]*@sha256:[0-9a-f]*\)$/\1/p' "$apps/compose.yaml" | sort -u)
  # A CA and a server certificate for this run, and a CA that did not sign it.
  for name in ca other-ca; do
    openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj "/CN=smoke-$name" \
      -keyout "$certs/$name.key" -out "$certs/$name.crt" 2>/dev/null
  done
  openssl req -newkey rsa:2048 -nodes -subj "/CN=$db" -keyout "$certs/server.key" -out "$certs/server.csr" 2>/dev/null
  printf 'subjectAltName=DNS:%s,DNS:%s\n' "$db" "$valkey" >"$certs/san.ext"
  openssl x509 -req -in "$certs/server.csr" -CA "$certs/ca.crt" -CAkey "$certs/ca.key" -CAcreateserial \
    -days 1 -extfile "$certs/san.ext" -out "$certs/server.crt" 2>/dev/null
  # Only TLS from the network, so a plain connection cannot pass by accident.
  printf 'local all all trust\nhost all all 127.0.0.1/32 trust\nhostssl all all all scram-sha-256\n' >"$certs/pg_hba.conf"
  chmod 755 "$certs"
  chmod 644 "$certs"/*

  docker run -d --name "$db" --network "$network" -e POSTGRES_PASSWORD=smoke \
    -v "$certs:/certs-in:ro" -v "$apps/db:/sql:ro" \
    -v "$apps/db/local-admin.sql:/docker-entrypoint-initdb.d/local-admin.sql:ro" \
    --entrypoint bash "$image" -c '
      mkdir /certs && cp /certs-in/server.* /certs-in/pg_hba.conf /certs/
      chown postgres /certs/* && chmod 600 /certs/server.key
      exec docker-entrypoint.sh postgres -c ssl=on -c ssl_cert_file=/certs/server.crt \
        -c ssl_key_file=/certs/server.key -c hba_file=/certs/pg_hba.conf' >/dev/null
  # Over TCP: the first start runs a temporary server that listens on its socket only.
  for _ in $(seq 150); do
    docker exec "$db" pg_isready -h 127.0.0.1 -q && break
    sleep 0.2
  done
  local passwords=()
  for role in OWNER API KITCHEN DISPATCH REPORT; do passwords+=(-e "DISHPATCH_DB_${role}_PASSWORD=smoke-$role"); done
  docker exec "${passwords[@]}" "$db" psql -q -U dishpatch_admin -d dishpatch -f /sql/setup.sql
}

start_valkey() { # with the certificates that start_database made
  local image
  image=$(sed -n 's/^ *image: *\(valkey\/valkey:[^ ]*@sha256:[0-9a-f]*\)$/\1/p' "$apps/compose.yaml")
  docker run -d --name "$valkey" --network "$network" -v "$certs:/certs:ro" "$image" valkey-server --port 0 --tls-port 6379 \
    --tls-cert-file /certs/server.crt --tls-key-file /certs/server.key --tls-ca-cert-file /certs/ca.crt \
    --tls-auth-clients no --requirepass smoke-VALKEY --save "" >/dev/null
}

start_queues() {
  local image name
  image=$(sed -n 's/^ *image: *\(softwaremill\/elasticmq-native:[^ ]*@sha256:[0-9a-f]*\)$/\1/p' "$apps/compose.yaml")
  docker run -d --name "$sqs" --network "$network" -v "$apps/queues/elasticmq.conf:/opt/elasticmq.conf:ro" "$image" >/dev/null
  queues=(-e AWS_ACCESS_KEY_ID=smoke -e AWS_SECRET_ACCESS_KEY=smoke)
  for name in kitchen dispatch status; do
    queues+=(-e "DISHPATCH_QUEUE_${name^^}_URL=http://$sqs:9324/000000000000/dishpatch-$name")
  done
}

if [[ "$service" == dishpatch-api ]]; then
  start_database
  start_valkey
  start_queues
  database=(--network "$network" -v "$certs:/certs:ro" -e "DISHPATCH_DB_HOST=$db" -e DISHPATCH_DB_NAME=dishpatch)
  settings=("${database[@]}" "${queues[@]}" -e DISHPATCH_DB_TLS_CA_FILE=/certs/ca.crt -e DISHPATCH_DB_PASSWORD=smoke-API
    -e DISHPATCH_AUTH_ISSUER=https://idp.example.com -e DISHPATCH_AUTH_AUDIENCE=dishpatch-api
    -e DISHPATCH_AUTH_CLIENT_ID=dishpatch-web
    -e "DISHPATCH_CACHE_HOST=$valkey" -e DISHPATCH_CACHE_PASSWORD=smoke-VALKEY
    -e DISHPATCH_PAYMENT_URL=http://payments.example.com
    -e SSL_CERT_FILE=/certs/ca.crt) # this run's CA in the place of the public ones
  owner=("${database[@]}" -e DISHPATCH_DB_TLS_CA_FILE=/certs/ca.crt -e DISHPATCH_DB_OWNER_PASSWORD=smoke-OWNER)
  check "migrate ends with 0" docker run --rm "${hardened[@]}" "${owner[@]}" "$image" migrate
  check "seed-demo ends with 0" docker run --rm "${hardened[@]}" "${owner[@]}" "$image" seed-demo
  check "a server certificate of another CA is refused" bash -c '! "$@" >/dev/null' _ \
    docker run --rm "${hardened[@]}" "${owner[@]}" -e DISHPATCH_DB_TLS_CA_FILE=/certs/other-ca.crt "$image" migrate
fi

if [[ "$service" == *-worker ]]; then
  start_database
  start_queues
  database=(--network "$network" -v "$certs:/certs:ro" -e "DISHPATCH_DB_HOST=$db" -e DISHPATCH_DB_NAME=dishpatch
    -e DISHPATCH_DB_TLS_CA_FILE=/certs/ca.crt)
  docker run --rm "${hardened[@]}" "${database[@]}" -e DISHPATCH_DB_OWNER_PASSWORD=smoke-OWNER dishpatch-api:local migrate >/dev/null
  role=${service#dishpatch-}
  role=${role%-worker}
  settings=("${database[@]}" "${queues[@]}" -e "DISHPATCH_DB_PASSWORD=smoke-${role^^}")
fi

docker run -d --name "$container" "${hardened[@]}" "${settings[@]}" -p 127.0.0.1::8080 -p 127.0.0.1::8081 "$image" >/dev/null
http="http://$(docker port "$container" 8080/tcp)"
management="http://$(docker port "$container" 8081/tcp)"

for _ in $(seq 100); do
  [[ "$(status "$management/readyz")" == 200 ]] && break
  sleep 0.1
done

check "/readyz answers 200" test "$(status "$management/readyz")" = 200
check "/healthz answers 200" test "$(status "$management/healthz")" = 200
check "/metrics answers 200" test "$(status "$management/metrics")" = 200
if [[ "$service" == *-worker ]]; then
  check "a worker has no public port" test "$(status "$http/")" = 000
else
  check "the public port has no /metrics" test "$(status "$http/metrics")" = 404
  check "the public port has no /healthz" test "$(status "$http/healthz")" = 404
fi
check "the image's user is 1654" test "$(docker image inspect -f '{{.Config.User}}' "$image")" = 1654
check "the process runs as UID 1654" test "$(docker top "$container" -eo pid,uid | awk 'NR == 2 { print $2 }')" = 1654

if [[ "$service" == dishpatch-api ]]; then
  version=$(curl -fsS --max-time 5 "$http/api/version" || true)
  check "a protected endpoint answers 401 without a token" test "$(status "$http/api/me")" = 401
  check "/api/version names the version" test -n "$(jq -r '.version // empty' <<<"$version")"
  restaurant=$(curl -fsS --max-time 5 "$http/api/restaurants" | jq -r '.[0].id' || true)
  for _ in 1 2; do curl -fsS --max-time 5 -o /dev/null "$http/api/restaurants/$restaurant/menu" || true; done
  check "the second menu comes from Valkey, over TLS" cache_hit
  if [[ -n "$expected_commit" ]]; then
    check "the commit is $expected_commit" test "$(jq -r .commit <<<"$version")" = "$expected_commit"
  fi
fi

if [[ "$service" == dishpatch-payment-provider ]]; then
  check "it authorizes a payment" test 201 = "$(status "$http/v1/authorizations" -H 'Content-Type: application/json' \
    -H 'Idempotency-Key: 00000000-0000-4000-8000-000000000001' -d '{"amountCents":100,"card":"valid"}')"
fi

started=$(date +%s)
docker stop --time 30 "$container" >/dev/null
took=$(($(date +%s) - started))
exit_code=$(docker inspect -f '{{.State.ExitCode}}' "$container")
check "SIGTERM ends it with 0 (got $exit_code)" test "$exit_code" = 0
# A service with a queue first lets its last receive end, which takes 5 seconds at most.
check "it stops soon when idle (${took}s)" test "$took" -lt 8

logs=$(docker logs "$container" 2>&1)
check "every log line is JSON with the service's name" \
  test "$(not_ours <<<"$logs")" = 0

set +e
wrong=$(docker run --rm "${hardened[@]}" "${settings[@]}" -e DISHPATCH_HTTP_PORT=wrong-value "$image" 2>&1)
wrong_exit=$?
set -e
check "a wrong setting ends it with 1 (got $wrong_exit)" test "$wrong_exit" = 1
check "the message names the setting" grep -q 'DISHPATCH_HTTP_PORT must be' <<<"$wrong"
check "the message does not repeat the value" test "$(grep -c wrong-value <<<"$wrong")" = 0

if ((failures > 0)); then
  echo "$failures check(s) failed. The container's log:"
  echo "$logs"
  exit 1
fi
echo "All checks passed: $image"
