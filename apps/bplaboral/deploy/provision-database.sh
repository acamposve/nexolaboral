#!/bin/sh
#
# Idempotent PostgreSQL provisioning for BPlaboral. Runs as the maintenance role (a role allowed
# to create roles/databases and to grant privileges); it does not connect to the platform schema.
#
# Required environment:
#   PGHOST, PGPORT, PGUSER, PGPASSWORD (maintenance connection)
#   BPLABORAL_MIGRATOR_PASSWORD, BPLABORAL_APP_PASSWORD (secret store; never echoed)
#
# The passwords are read by psql with \getenv from the environment, so they are not placed in the
# process argument list. The SQL files contain no credentials.

set -eu

: "${PGHOST:?PGHOST is required}"
: "${PGPORT:?PGPORT is required}"
: "${PGUSER:?PGUSER is required}"
: "${PGPASSWORD:?PGPASSWORD is required}"
: "${BPLABORAL_MIGRATOR_PASSWORD:?BPLABORAL_MIGRATOR_PASSWORD is required}"
: "${BPLABORAL_APP_PASSWORD:?BPLABORAL_APP_PASSWORD is required}"

export BPLABORAL_MIGRATOR_PASSWORD BPLABORAL_APP_PASSWORD

ROOT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)

psql -v ON_ERROR_STOP=1 \
    --host "$PGHOST" \
    --port "$PGPORT" \
    --username "$PGUSER" \
    --dbname postgres \
    --file "$ROOT_DIR/sql/01-provision-database.sql"

psql -v ON_ERROR_STOP=1 \
    --host "$PGHOST" \
    --port "$PGPORT" \
    --username "$PGUSER" \
    --dbname bplaboral \
    --file "$ROOT_DIR/sql/02-grant-app-role.sql"
