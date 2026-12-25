#!/usr/bin/env bash
# Builds the image of every service: each folder of apps/ with a Dockerfile becomes
# dishpatch-<folder>:local.
#
# Usage: scripts/build-images.sh [commit] [nuget-cache]
# With a NuGet folder (like ~/.nuget/packages) the builds take the packages from there.
set -euo pipefail

commit=${1:-unknown}
options=(--platform linux/amd64 --load --build-arg "GIT_COMMIT=$commit")
if [[ -n "${2:-}" ]]; then options+=(--build-context "nuget-cache=$2"); fi

cd "$(dirname "$0")/.."
for dockerfile in */Dockerfile; do
  service=$(dirname "$dockerfile")
  echo "== $service"
  docker buildx build "${options[@]}" --file "$dockerfile" --tag "dishpatch-$service:local" .
done
