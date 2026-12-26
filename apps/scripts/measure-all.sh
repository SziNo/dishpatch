#!/usr/bin/env bash
# measure-startup.sh for the four services, with the settings and the network of the running local stack
# (docker compose up --wait). The second copy of a worker takes no harm and does none.
#
# Usage: scripts/measure-all.sh [runs] [cpus] [service...]
set -euo pipefail

here=$(dirname "$0")
runs=${1:-7}
cpus=${2:-1}
settings=$(mktemp)
trap 'rm -f "$settings"' EXIT

services=("${@:3}")
((${#services[@]})) || services=(api payment-provider kitchen-worker dispatch-worker)

for service in "${services[@]}"; do
  running=$(docker compose --file "$here/../compose.yaml" ps --quiet "$service")
  [[ -n "$running" ]] || { echo "$service is not running" >&2; exit 1; }
  docker inspect --format '{{range .Config.Env}}{{println .}}{{end}}' "$running" | awk '/^(DISHPATCH|AWS)_/ && !/^DISHPATCH_FAULTS_/' >"$settings"
  network=$(docker inspect --format '{{range $name, $_ := .NetworkSettings.Networks}}{{$name}}{{end}}' "$running")
  "$here/measure-startup.sh" "dishpatch-$service:local" "$runs" "$cpus" --network "$network" --env-file "$settings"
done
