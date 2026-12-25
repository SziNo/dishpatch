#!/usr/bin/env bash
# Measures an image: its size, the time from "docker start" to the first 200 on /readyz, and the
# memory after it. The container has the limits given, and is made before the clock starts.
#
# Usage: scripts/measure-startup.sh <image> [runs] [cpus] [docker options...]
# The options are for "docker create", for example the settings and the network of a service that
# needs a database (apps/api/README.md has the whole command).
# Needs: docker, curl.
set -euo pipefail

image=${1:?usage: measure-startup.sh <image> [runs] [cpus]}
runs=${2:-10}
cpus=${3:-1}
options=("${@:4}")
container="dishpatch-measure-$$"
trap 'docker rm -f "$container" >/dev/null 2>&1 || true' EXIT

times=()
memory=()
for _ in $(seq "$runs"); do
  docker create --name "$container" --read-only --tmpfs /tmp --memory 256m --cpus "$cpus" \
    -p 127.0.0.1:18081:8081 "${options[@]}" "$image" >/dev/null
  start=$(date +%s%N)
  docker start "$container" >/dev/null
  until curl -sf -o /dev/null --max-time 1 http://127.0.0.1:18081/readyz; do
    (($(date +%s%N) - start < 30000000000)) || { echo "not ready in 30 s" >&2; exit 1; }
    sleep 0.01
  done
  times+=($((($(date +%s%N) - start) / 1000000)))
  memory+=("$(docker stats --no-stream --format '{{.MemUsage}}' "$container" | cut -d/ -f1 | tr -d ' ')")
  docker rm -f "$container" >/dev/null
done

size=$(docker image inspect -f '{{.Size}}' "$image")
mapfile -t sorted < <(printf '%s\n' "${times[@]}" | sort -n)
echo "$image, $runs starts, $cpus CPU"
echo "size:   $((size / 1000000)) MB"
echo "ready:  median ${sorted[$((runs / 2))]} ms, min ${sorted[0]} ms, max ${sorted[$((runs - 1))]} ms"
echo "memory: ${memory[*]}"
