#!/usr/bin/env bash
# Runs a built image the way the platform will: UID 1654, a read-only root filesystem, no
# capabilities, limited memory and CPU. Checks the ports, the logs, wrong settings and the shutdown.
#
# Usage: scripts/smoke-test.sh <image> <service-name> [expected-commit]
# Needs: docker, curl, jq.
set -euo pipefail

image=${1:?usage: smoke-test.sh <image> <service-name> [expected-commit]}
service=${2:?usage: smoke-test.sh <image> <service-name> [expected-commit]}
expected_commit=${3:-}
container="dishpatch-smoke-$$"
trap 'docker rm -f "$container" >/dev/null 2>&1 || true' EXIT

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
status() { curl -s -o /dev/null -w '%{http_code}' --max-time 5 "$@" || true; }

hardened=(--read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges --memory 256m --cpus 1)
docker run -d --name "$container" "${hardened[@]}" -p 127.0.0.1::8080 -p 127.0.0.1::8081 "$image" >/dev/null
http="http://$(docker port "$container" 8080/tcp)"
management="http://$(docker port "$container" 8081/tcp)"

for _ in $(seq 100); do
  [[ "$(status "$management/readyz")" == 200 ]] && break
  sleep 0.1
done

check "/readyz answers 200" test "$(status "$management/readyz")" = 200
check "/healthz answers 200" test "$(status "$management/healthz")" = 200
check "/metrics answers 200" test "$(status "$management/metrics")" = 200
check "the public port has no /metrics" test "$(status "$http/metrics")" = 404
check "the public port has no /healthz" test "$(status "$http/healthz")" = 404
check "the image's user is 1654" test "$(docker image inspect -f '{{.Config.User}}' "$image")" = 1654
check "the process runs as UID 1654" test "$(docker top "$container" -eo pid,uid | awk 'NR == 2 { print $2 }')" = 1654

if [[ "$service" == dishpatch-api ]]; then
  version=$(curl -fsS --max-time 5 "$http/api/version" || true)
  check "/api/version names the version" test -n "$(jq -r '.version // empty' <<<"$version")"
  if [[ -n "$expected_commit" ]]; then
    check "the commit is $expected_commit" test "$(jq -r .commit <<<"$version")" = "$expected_commit"
  fi
fi

started=$(date +%s)
docker stop --time 30 "$container" >/dev/null
took=$(($(date +%s) - started))
exit_code=$(docker inspect -f '{{.State.ExitCode}}' "$container")
check "SIGTERM ends it with 0 (got $exit_code)" test "$exit_code" = 0
check "it stops at once when idle (${took}s)" test "$took" -lt 5

logs=$(docker logs "$container" 2>&1)
check "every log line is JSON with the service's name" \
  test "$(not_ours <<<"$logs")" = 0

set +e
wrong=$(docker run --rm "${hardened[@]}" -e DISHPATCH_HTTP_PORT=wrong-value "$image" 2>&1)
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
