#!/usr/bin/env bash
# Shared helpers for the staging-only exercise. Secrets arrive as environment variables from the
# GitHub staging environment; this file never prints them.
set -euo pipefail

# Each mechanism keeps its state in its own directory: the exercise writes `.staging-ai/exercise` and the
# release gate writes `.staging-ai/smoke` (see smoke.sh). Sharing one directory meant an exercise teardown
# deleted the gate's state with `rm -rf`, so the next gate run provisioned a new company and a new local
# account and the empty ones accumulated. The worker scripts keep using `.staging-ai` itself: that is
# shared machinery (kill switch, watchdog), not per-mechanism state.
STATE_DIR="${STATE_DIR:-/opt/convenciones/.staging-ai/exercise}"
STATE_FILE="${STATE_FILE:-$STATE_DIR/state.env}"
SSH_TARGET="${SSH_TARGET:?SSH_TARGET is required}"
if [ -n "${STAGING_API_URL:-}" ]; then
  STAGING_API_URL="${STAGING_API_URL%/}"
fi

require_env() {
  local name
  for name in "$@"; do
    if [ -z "${!name:-}" ]; then
      echo "missing required environment value: $name" >&2
      exit 1
    fi
  done
}

require_oidc_env() {
  require_env STAGING_OIDC_AUTHORITY STAGING_OIDC_CLIENT_ID STAGING_OIDC_REDIRECT_URI
}

ssh_staging() {
  ssh -o BatchMode=yes -o StrictHostKeyChecking=yes "$SSH_TARGET" "$@"
}

save_state() {
  ssh_staging "umask 077; mkdir -p '$STATE_DIR'; cat > '$STATE_FILE'"
}

append_state() {
  ssh_staging "umask 077; cat >> '$STATE_FILE'"
}

state_exists() {
  ssh_staging "test -s '$STATE_FILE'"
}

load_state() {
  local tmp
  tmp="$(mktemp)"
  chmod 600 "$tmp"
  ssh_staging "cat '$STATE_FILE'" >"$tmp"
  # shellcheck disable=SC1090
  . "$tmp"
  rm -f "$tmp"
}

# Runs psql against the Convenciones database. When CONVENCIONES_DB_CONTAINER is set, the query goes
# through the database container on the droplet (the internal platform network is not reachable from
# the runner). Otherwise it uses the connection parts directly, for a database that is reachable from
# the runner. The password is never placed on a command line.
psql_run() {
  if [ -n "${CONVENCIONES_DB_CONTAINER:-}" ]; then
    local remote="docker exec -i $(printf '%q' "$CONVENCIONES_DB_CONTAINER")"
    remote+=" psql -U $(printf '%q' "$CONVENCIONES_DB_USER")"
    remote+=" -d $(printf '%q' "$CONVENCIONES_DB_NAME")"
    remote+=" -v ON_ERROR_STOP=1 --no-psqlrc"
    local argument
    for argument in "$@"; do
      remote+=" $(printf '%q' "$argument")"
    done
    ssh_staging "$remote"
    return
  fi

  PGPASSWORD="${CONVENCIONES_DB_PASSWORD:-}" PGSSLMODE="${CONVENCIONES_DB_SSLMODE:-require}" psql \
    --host "${CONVENCIONES_DB_HOST:?}" \
    --port "${CONVENCIONES_DB_PORT:-5432}" \
    --username "${CONVENCIONES_DB_USER:?}" \
    --dbname "${CONVENCIONES_DB_NAME:?}" \
    --set ON_ERROR_STOP=1 \
    --no-psqlrc \
    "$@"
}

psql_scalar() {
  psql_run -tA -c "$1"
}

# The platform login page is an ordinary browser form. Reproduce the Authorization Code + PKCE flow
# here so the exercise can use pre-provisioned platform users; no password grant is available.
api_token() {
  local email="$1" password="$2"
  require_oidc_env

  local authority="${STAGING_OIDC_AUTHORITY%/}"
  local work
  work="$(mktemp -d)"
  chmod 700 "$work"
  trap 'rm -rf "$work"' EXIT

  local verifier challenge state location login_url return_url anti status
  local code token_json token
  verifier="$(python3 -c 'import secrets; print(secrets.token_urlsafe(48))')"
  challenge="$(printf '%s' "$verifier" | openssl dgst -sha256 -binary | openssl base64 -A | tr '+/' '-_' | tr -d '=')"
  state="$(python3 -c 'import secrets; print(secrets.token_urlsafe(24))')"

  local authorize_url
  authorize_url="$(python3 - "$authority" "$STAGING_OIDC_CLIENT_ID" "$STAGING_OIDC_REDIRECT_URI" "$state" "$challenge" <<'PY'
import sys, urllib.parse
authority, client, redirect, state, challenge = sys.argv[1:]
query = urllib.parse.urlencode({
    "client_id": client,
    "response_type": "code",
    "scope": "openid profile email roles",
    "redirect_uri": redirect,
    "state": state,
    "code_challenge": challenge,
    "code_challenge_method": "S256",
})
print(f"{authority}/connect/authorize?{query}")
PY
)"

  location_headers() {
    awk 'tolower($1) == "location:" { print $2 }' "$1" | tail -n 1 | tr -d '\r'
  }

  curl -sS -D "$work/authorize.headers" -o /dev/null \
    -c "$work/cookies" -b "$work/cookies" "$authorize_url"
  location="$(location_headers "$work/authorize.headers")"
  [ -n "$location" ] || {
    echo "the platform authorize endpoint did not redirect to its login page" >&2
    exit 1
  }

  case "$location" in
    http://* | https://*) login_url="$location" ;;
    /*) login_url="$authority$location" ;;
    *) login_url="$authority/$location" ;;
  esac

  curl -sS -c "$work/cookies" -b "$work/cookies" "$login_url" -o "$work/login.html"
  anti="$(python3 - "$work/login.html" <<'PY'
import sys
from html.parser import HTMLParser

class Inputs(HTMLParser):
    def __init__(self):
        super().__init__()
        self.values = {}

    def handle_starttag(self, tag, attrs):
        if tag == "input":
            values = dict(attrs)
            if "name" in values and "value" in values:
                self.values[values["name"]] = values["value"]

parser = Inputs()
parser.feed(open(sys.argv[1], encoding="utf-8").read())
print(parser.values.get("__RequestVerificationToken", ""))
PY
)"
  return_url="$(python3 - "$work/login.html" <<'PY'
import sys
from html.parser import HTMLParser

class Inputs(HTMLParser):
    def __init__(self):
        super().__init__()
        self.values = {}

    def handle_starttag(self, tag, attrs):
        if tag == "input":
            values = dict(attrs)
            if "name" in values and "value" in values:
                self.values[values["name"]] = values["value"]

parser = Inputs()
parser.feed(open(sys.argv[1], encoding="utf-8").read())
print(parser.values.get("returnUrl", ""))
PY
)"
  [ -n "$anti" ] && [ -n "$return_url" ] || {
    echo "the platform login page did not expose the expected form fields" >&2
    exit 1
  }

  (
    export OIDC_EMAIL="$email" OIDC_PASSWORD="$password"
    export OIDC_RETURN_URL="$return_url" OIDC_ANTIFORGERY="$anti"
    python3 - "$work/login.body" <<'PY'
import os, sys, urllib.parse
body = urllib.parse.urlencode({
    "email": os.environ["OIDC_EMAIL"],
    "password": os.environ["OIDC_PASSWORD"],
    "returnUrl": os.environ["OIDC_RETURN_URL"],
    "__RequestVerificationToken": os.environ["OIDC_ANTIFORGERY"],
})
open(sys.argv[1], "w", encoding="utf-8").write(body)
PY
  )

  status="$(curl -sS -D "$work/login.headers" -o /dev/null -w '%{http_code}' \
    -c "$work/cookies" -b "$work/cookies" -X POST "$authority/connect/login" \
    -H 'Content-Type: application/x-www-form-urlencoded' \
    --data-binary @"$work/login.body")"
  [ "$status" = "302" ] || {
    echo "platform login failed (HTTP $status)" >&2
    exit 1
  }
  location="$(location_headers "$work/login.headers")"
  [ -n "$location" ] || {
    echo "platform login did not redirect back to the authorize endpoint" >&2
    exit 1
  }
  case "$location" in
    http://* | https://*) login_url="$location" ;;
    /*) login_url="$authority$location" ;;
    *) login_url="$authority/$location" ;;
  esac

  curl -sS -D "$work/authorize2.headers" -o /dev/null \
    -c "$work/cookies" -b "$work/cookies" "$login_url"
  location="$(location_headers "$work/authorize2.headers")"
  [ -n "$location" ] || {
    echo "the platform authorize endpoint did not redirect back to the application" >&2
    exit 1
  }

  code="$(python3 - "$location" <<'PY'
import sys, urllib.parse
query = urllib.parse.parse_qs(urllib.parse.urlparse(sys.argv[1]).query)
print(query.get("code", [""])[0])
PY
)"
  returned_state="$(python3 - "$location" <<'PY'
import sys, urllib.parse
query = urllib.parse.parse_qs(urllib.parse.urlparse(sys.argv[1]).query)
print(query.get("state", [""])[0])
PY
)"
  [ -n "$code" ] || {
    echo "the platform did not return an authorization code" >&2
    exit 1
  }
  [ "$returned_state" = "$state" ] || {
    echo "the platform returned an unexpected authorization state" >&2
    exit 1
  }

  (
    export OIDC_CODE="$code" OIDC_VERIFIER="$verifier"
    export OIDC_REDIRECT="$STAGING_OIDC_REDIRECT_URI"
    export OIDC_CLIENT="$STAGING_OIDC_CLIENT_ID"
    python3 - "$work/token.body" <<'PY'
import os, sys, urllib.parse
body = urllib.parse.urlencode({
    "grant_type": "authorization_code",
    "code": os.environ["OIDC_CODE"],
    "redirect_uri": os.environ["OIDC_REDIRECT"],
    "client_id": os.environ["OIDC_CLIENT"],
    "code_verifier": os.environ["OIDC_VERIFIER"],
})
open(sys.argv[1], "w", encoding="utf-8").write(body)
PY
  )

  token_json="$(curl -sS -X POST "$authority/connect/token" \
    -H 'Content-Type: application/x-www-form-urlencoded' \
    --data-binary @"$work/token.body")"
  token="$(printf '%s' "$token_json" | jq -r '.access_token // empty')"
  [ -n "$token" ] || {
    echo "could not obtain a staging access token" >&2
    exit 1
  }
  printf '%s' "$token"
}

http_status() {
  local token="$1" path="$2"
  curl -sS -o /dev/null -w '%{http_code}' \
    -H "Authorization: Bearer $token" \
    "$STAGING_API_URL$path"
}

require_404() {
  local token="$1" path="$2" code
  code="$(http_status "$token" "$path")"
  if [ "$code" != "404" ]; then
    echo "cross-tenant check failed: $path returned $code (expected 404)" >&2
    exit 1
  fi
  printf '| %s | %s | 404 expected |\n' "$path" "$code" >>"${GITHUB_STEP_SUMMARY:-/dev/null}"
}

# Local document storage lives in the dedicated volume on the droplet. The row is the only record of
# the key, so teardown removes the file before deleting the row.
delete_document_file() {
  local path="$1"
  require_env DOCUMENTS_LOCAL_ROOT
  ssh_staging "rm -f -- $(printf '%q' "$DOCUMENTS_LOCAL_ROOT/$path")"
}
