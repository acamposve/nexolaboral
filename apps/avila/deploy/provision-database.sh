#!/bin/sh
#
# Idempotent PostgreSQL provisioning for Avila. Runs as the maintenance role (a role allowed to
# create roles/databases and to grant privileges); it does not connect to the platform schema.
#
# Required environment:
#   PGHOST, PGPORT, PGUSER, PGPASSWORD (maintenance connection)
#   AVILA_MIGRATOR_PASSWORD, AVILA_APP_PASSWORD, AVILA_IDENTITY_PASSWORD, AVILA_PLATFORM_PASSWORD
#
# The passwords are read by psql with \getenv from the environment, so they are not placed in the
# process argument list. The SQL files contain no credentials.

set -eu

: "${PGHOST:?PGHOST is required}"
: "${PGPORT:?PGPORT is required}"
: "${PGUSER:?PGUSER is required}"
: "${PGPASSWORD:?PGPASSWORD is required}"
: "${AVILA_MIGRATOR_PASSWORD:?AVILA_MIGRATOR_PASSWORD is required}"
: "${AVILA_APP_PASSWORD:?AVILA_APP_PASSWORD is required}"
: "${AVILA_IDENTITY_PASSWORD:?AVILA_IDENTITY_PASSWORD is required}"
: "${AVILA_PLATFORM_PASSWORD:?AVILA_PLATFORM_PASSWORD is required}"

export AVILA_MIGRATOR_PASSWORD AVILA_APP_PASSWORD AVILA_IDENTITY_PASSWORD AVILA_PLATFORM_PASSWORD

ROOT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)

psql -v ON_ERROR_STOP=1 \
    --host "$PGHOST" \
    --port "$PGPORT" \
    --username "$PGUSER" \
    --dbname postgres \
    --file "$ROOT_DIR/sql/01-provision-database.sql"

if [ "$(psql -v ON_ERROR_STOP=1 \
    --host "$PGHOST" \
    --port "$PGPORT" \
    --username "$PGUSER" \
    --dbname avila \
    -tAc "SELECT to_regclass('admin.companies') IS NOT NULL")" = "t" ]; then
    psql -v ON_ERROR_STOP=1 \
        --host "$PGHOST" \
        --port "$PGPORT" \
        --username "$PGUSER" \
        --dbname avila \
        --file "$ROOT_DIR/sql/02-grant-app-roles.sql"
    echo "avila grants applied."
else
    echo "avila schema not found; grants will be applied by Avila.Migrator (or rerun this script after migrations)."
fi
