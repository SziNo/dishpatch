#!/usr/bin/env bash
# Builds the API of another release: this code with releases/<version>.patch, as the image dishpatch-api:<version>.
# releases/README.md says what is wrong with each one. The code in this folder does not change.
#
# Usage: scripts/build-release.sh 0.2.0 [nuget-cache]
set -euo pipefail

version=$1
apps=$(cd "$(dirname "$0")/.." && pwd)
patch="$apps/releases/$version.patch"
copy=$(mktemp -d)
trap 'rm -rf "$copy"' EXIT

(cd "$apps" && tar --create --exclude=bin --exclude=obj --exclude=TestResults \
  global.json nuget.config Directory.Build.props Directory.Packages.props .editorconfig shared/src api/src api/Dockerfile) |
  tar --extract --directory "$copy"
(cd "$copy" && git apply "$patch") ||
  { echo "FAIL  releases/$version.patch does not fit the code any more: make it again (releases/README.md)"; exit 1; }

# A commit of its own, as a real release has: always the same one for the same patch.
options=(--platform linux/amd64 --load --build-arg "GIT_COMMIT=$(git hash-object "$patch" | cut -c1-7)")
if [[ -n "${2:-}" ]]; then options+=(--build-context "nuget-cache=$2"); fi
docker buildx build "${options[@]}" --file "$copy/api/Dockerfile" --tag "dishpatch-api:$version" "$copy"
