#!/usr/bin/env bash
# The frontend in a real browser: the production build under the strict CSP, against the local stack
# with Keycloak. The stack is started from nothing and removed; the ports are the developer stack's,
# so that one must be stopped.
#
# Usage: scripts/browser-check.sh        (needs the images of scripts/build-images.sh, Node.js, and
#        "npm ci" in frontend/; the browser is a container)
set -euo pipefail

cd "$(dirname "$0")/.."
compose=(docker compose --project-name dishpatch-browser --file compose.yaml)
[[ -n "${CI:-}" ]] || compose+=(--file compose.limits.yaml) # a developer's machine has other work too
trap '"${compose[@]}" down --volumes --timeout 5 >/dev/null 2>&1 || true' EXIT
failed() { "${compose[@]}" logs --no-color --tail 100; echo "FAIL  $1"; exit 1; }

export DISHPATCH_SIMULATION_SPEED=20
npm --prefix frontend run build
"${compose[@]}" up --detach --no-build --quiet-pull >/dev/null 2>&1 || failed "the start"
for url in http://127.0.0.1:8081/readyz http://127.0.0.1:8180/realms/dishpatch/.well-known/openid-configuration; do
  curl -fsS --retry 90 --retry-delay 1 --retry-all-errors --max-time 3 -o /dev/null "$url" 2>/dev/null || failed "$url"
done

"${compose[@]}" run --rm --quiet-pull --env CI --user "$(id -u):$(id -g)" --env HOME=/tmp browser || failed "the browser tests"
echo "PASS  the browser tests"
