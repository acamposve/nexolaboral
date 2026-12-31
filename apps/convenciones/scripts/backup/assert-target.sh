#!/usr/bin/env bash
# Refuses a backup target that is not the explicitly configured production host.
#
# Runs before the dump reads anything. The connection string must carry a host, and it must equal the
# explicitly configured production host exactly.
#
# Usage: assert-target.sh <connection-string> <expected-host>
set -euo pipefail

connection="${1:-}"
expected="${2:-}"

fail() {
  echo "backup target refused: $*" >&2
  exit 1
}

[ -n "$connection" ] || fail "no connection string was provided"
[ -n "$expected" ] || fail "the expected host is not configured (BACKUP_EXPECTED_DB_HOST)"

# Host out of a key/value connection string (Host=… / Server=…), or out of a URI (postgres://user@host:port/db).
host=""
if [[ "$connection" =~ [Hh][Oo][Ss][Tt]=([^;\ ]+) ]]; then
  host="${BASH_REMATCH[1]}"
elif [[ "$connection" =~ [Ss][Ee][Rr][Vv][Ee][Rr]=([^;\ ]+) ]]; then
  host="${BASH_REMATCH[1]}"
elif [[ "$connection" =~ ^[a-zA-Z0-9+]+://([^@/]*@)?([^:/?]+) ]]; then
  host="${BASH_REMATCH[2]}"
fi

[ -n "$host" ] || fail "no host could be read from the connection string"

host_lower="$(printf '%s' "$host" | tr '[:upper:]' '[:lower:]')"
expected_lower="$(printf '%s' "$expected" | tr '[:upper:]' '[:lower:]')"

[ "$host_lower" = "$expected_lower" ] ||
  fail "host '$host' is not the configured production host '$expected'"

echo "backup target accepted: $host"
