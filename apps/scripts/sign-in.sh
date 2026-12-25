#!/usr/bin/env bash
# Signs a demo user in at the local Keycloak, the way the browser does (the code flow with PKCE), and
# prints the access token.
#
# Usage: token=$(scripts/sign-in.sh customer-1)
# Needs: curl, jq, openssl.
set -euo pipefail

user=${1:?usage: sign-in.sh <user>}
issuer=${DISHPATCH_AUTH_ISSUER:-http://localhost:8180/realms/dishpatch}
redirect=http://localhost:5173/callback
cookies=$(mktemp)
trap 'rm -f "$cookies"' EXIT

base64url() { base64 -w0 | tr '+/' '-_' | tr -d '='; }
verifier=$(openssl rand 32 | base64url)
challenge=$(printf %s "$verifier" | openssl dgst -sha256 -binary | base64url)

form=$(curl -fsS --max-time 20 --cookie-jar "$cookies" --get "$issuer/protocol/openid-connect/auth" \
  --data response_type=code --data client_id=dishpatch-web --data-urlencode "scope=openid profile" \
  --data-urlencode "redirect_uri=$redirect" --data code_challenge_method=S256 --data "code_challenge=$challenge" |
  sed -n 's/.*<form[^>]*action="\([^"]*\)".*/\1/p' | sed 's/&amp;/\&/g')
location=$(curl -fsS --max-time 20 --cookie "$cookies" --output /dev/null --write-out '%{redirect_url}' "$form" \
  --data-urlencode "username=$user" --data-urlencode "password=${DISHPATCH_DEMO_PASSWORD:-dishpatch}")
code=$(sed -n 's/.*[?&]code=\([^&]*\).*/\1/p' <<<"$location")
[[ -n "$code" ]] || { echo "sign-in failed for $user" >&2; exit 1; }
curl -fsS --max-time 20 "$issuer/protocol/openid-connect/token" --data grant_type=authorization_code \
  --data client_id=dishpatch-web --data-urlencode "code=$code" --data-urlencode "redirect_uri=$redirect" \
  --data "code_verifier=$verifier" | jq -er .access_token
