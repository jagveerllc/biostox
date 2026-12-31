#!/usr/bin/env bash
# The compose smoke test CI runs (cloudbuild/ci.yaml) against a running stack, test/e2e/README.md's by default. Needs
# bash, curl and jq.
#
#   scripts/compose-smoke.sh [http://localhost:18140]
set -euo pipefail

base=${1:-http://localhost:18140}

status=$(curl -s -o /dev/null -w '%{http_code}' "$base/health/ready")
[[ $status == 404 ]] || { echo "FAIL  /health/ready answered $status, not 404: it is for whoever runs the app" >&2; exit 1; }
echo "ok    the API's own checks aren't public"

config=$(curl -fsS "$base/api/config")
if ! jq -e '.signIn.authority != null and .account.account != null and .customization.instance.id == "biostox"' <<<"$config" >/dev/null; then
  echo "FAIL  /api/config: sign-in, the account center and instance biostox, got $config" >&2
  exit 1
fi
echo "ok    /api/config: sign-in, the account center, instance biostox"

curl -fsS "$base/" | grep '<app-root' >/dev/null
echo "ok    the SPA's index"

curl -fsS "$base/3rdpartylicenses.txt" | grep '^License: ' >/dev/null ||
  { echo "FAIL  /3rdpartylicenses.txt has no licenses" >&2; exit 1; }
echo "ok    the licenses of the web app's npm dependencies"

# A large workspaces claim must reach Biostox through nginx and Kestrel: the dummy bearer gets 401, a header that is too
# large 400 or 431.
big=$(head -c 15000 /dev/zero | tr '\0' 'a')
status=$(curl -sS -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $big" "$base/api/workspaces")
if [[ $status != 401 ]]; then
  echo "FAIL  expected 401 for a 15 KB bearer token, got $status" >&2
  exit 1
fi
echo "ok    a 15 KB bearer token reaches authentication and is refused"
