#!/usr/bin/env bash
# Makes alerts/slo-rules.yaml out of catalog/slos.yaml, with Sloth.
#
# Usage: scripts/slo-rules.sh            writes the file
#        scripts/slo-rules.sh --check    fails when the file is not what Sloth would write
set -euo pipefail

cd "$(dirname "$0")/.."
rules=$(docker run --rm --interactive --network none \
  ghcr.io/slok/sloth:v0.16.0@sha256:f0f0075b0d45c1cf684e92947508cc1d5bf573925f785f803a439b2306c8b9a5 \
  --no-log generate --input /dev/stdin <catalog/slos.yaml |
  # Sloth writes a YAML document for each service, and Prometheus reads only the first one, without a word: so make it one.
  awk '/^---$/ { if (++documents > 1) { skip = 1; next } } skip { if (/^groups:/) skip = 0; next } { print }')
if [[ "${1:-}" == --check ]]; then
  diff alerts/slo-rules.yaml - <<<"$rules" >/dev/null || { echo "FAIL  alerts/slo-rules.yaml is old: run scripts/slo-rules.sh"; exit 1; }
  echo "PASS  alerts/slo-rules.yaml is what catalog/slos.yaml says"
else
  printf '%s\n' "$rules" >alerts/slo-rules.yaml
fi
