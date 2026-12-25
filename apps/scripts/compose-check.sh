#!/usr/bin/env bash
# Starts the local stack from nothing, starts it again on the same data, and removes it. It has its
# own project name, so the data of the developer's stack is not touched; the ports are the same, so
# that stack must be stopped.
#
# Usage: scripts/compose-check.sh        (needs the image dishpatch-api:local)
set -euo pipefail

compose=(docker compose --project-name dishpatch-check --file "$(dirname "$0")/../compose.yaml")
trap '"${compose[@]}" down --volumes --timeout 5 >/dev/null 2>&1 || true' EXIT

for round in first second; do
  "${compose[@]}" up --detach --no-build --quiet-pull >/dev/null 2>&1 ||
    { "${compose[@]}" logs --no-color; echo "FAIL  the $round start"; exit 1; }
  curl -fsS --retry 30 --retry-delay 1 --retry-all-errors --max-time 3 -o /dev/null http://127.0.0.1:8081/readyz 2>/dev/null ||
    { "${compose[@]}" logs --no-color; echo "FAIL  /readyz after the $round start"; exit 1; }
  echo "PASS  the $round start: every step ended with 0, and /readyz answers 200"
  "${compose[@]}" down --timeout 10 >/dev/null 2>&1 # the volume stays
done
