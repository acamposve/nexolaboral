#!/usr/bin/env bash
# Tests for scripts/backup/assert-target.sh. Runs offline: no database, no network, no secrets.
set -uo pipefail

script="$(cd "$(dirname "$0")/../.." && pwd)/scripts/backup/assert-target.sh"
failures=0

check() {
  local description="$1" expected_exit="$2"
  shift 2
  local output exit_code
  output="$(bash "$script" "$@" 2>&1)"
  exit_code=$?
  if [ "$exit_code" -ne "$expected_exit" ]; then
    echo "FAIL: $description (expected exit $expected_exit, got $exit_code)" >&2
    echo "      $output" >&2
    failures=$((failures + 1))
  else
    echo "ok: $description"
  fi
}

production='Host=prod-db.example.test;Port=5432;Database=postgres;Username=postgres;Password=secret'

check "no connection string" 1 "" "prod-db.example.test"
check "no expected host" 1 "$production" ""
check "a different host is refused" 1 "$production" "other-db.example.test"
check "a host without the expected value is refused" 1 "Host=;Database=postgres" "prod-db.example.test"
check "the configured host is accepted" 0 "$production" "prod-db.example.test"
check "host matching is case-insensitive" 0 "$production" "PROD-DB.EXAMPLE.TEST"
# A URI form, with user info but no password: the guard cares about the host and nothing else, and the
# repository's secret scanner (rightly) flags any URL that embeds one.
check "a URI connection string is understood" 0 "postgresql://postgres@prod-db.example.test:5432/postgres" "prod-db.example.test"
check "Server= is understood" 0 "Server=prod-db.example.test;Database=postgres" "prod-db.example.test"

if [ "$failures" -ne 0 ]; then
  echo "$failures assertion(s) failed" >&2
  exit 1
fi

echo "all assert-target assertions passed"
