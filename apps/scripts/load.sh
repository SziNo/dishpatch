#!/usr/bin/env bash
# Starts the local stack with the settings for load, and sends the simulated customers.
#
# Usage: scripts/load.sh [smoke|steady|rush|spike] [minutes]
# The stack stays up. Switch a fault while it runs by changing faults/faults.json.
set -euo pipefail

compose=(docker compose --env-file "$(dirname "$0")/../loadgen/load.env" --file "$(dirname "$0")/../compose.yaml")
export DISHPATCH_LOAD_PROFILE=${1:-smoke} DISHPATCH_LOAD_MINUTES=${2:-}

"${compose[@]}" up --detach --wait >/dev/null
for address in http://127.0.0.1:8081/readyz http://127.0.0.1:8180/realms/dishpatch; do
  curl -fsS --retry 60 --retry-delay 1 --retry-all-errors --max-time 3 -o /dev/null "$address" 2>/dev/null ||
    { echo "$address does not answer" >&2; exit 1; }
done
"${compose[@]}" run --rm loadgen
