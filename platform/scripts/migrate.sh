#!/bin/sh
#
# Applies the platform role bootstrap and the SQL migrations in order.
# It is a one-shot operation; the API never runs migrations at startup.
#
# Required environment (or psql defaults):
#   PGHOST, PGPORT, PGUSER, PGPASSWORD, PGDATABASE
#
# The caller must be allowed to create roles and objects in the target database.

set -eu

ROOT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
MIGRATIONS_DIR=${MIGRATIONS_DIR:-"$ROOT_DIR/db/migrations"}
ROLES_SQL=${ROLES_SQL:-"$ROOT_DIR/db/roles.sql"}

if [ ! -d "$MIGRATIONS_DIR" ]; then
    echo "migrations directory not found: $MIGRATIONS_DIR" >&2
    exit 1
fi

if [ ! -f "$ROLES_SQL" ]; then
    echo "role bootstrap file not found: $ROLES_SQL" >&2
    exit 1
fi

psql -v ON_ERROR_STOP=1 -f "$ROLES_SQL"

psql -v ON_ERROR_STOP=1 <<'SQL'
CREATE TABLE IF NOT EXISTS public.schema_migrations (
    version    text        PRIMARY KEY,
    applied_at timestamptz NOT NULL DEFAULT now()
);
SQL

for migration in "$MIGRATIONS_DIR"/*.sql; do
    [ -f "$migration" ] || continue

    version=$(basename "$migration" .sql)
    applied=$(psql -v ON_ERROR_STOP=1 -tAc \
        "SELECT 1 FROM public.schema_migrations WHERE version = '$version'")

    if [ "$applied" = "1" ]; then
        echo "already applied: $version"
        continue
    fi

    echo "applying: $version"
    psql -v ON_ERROR_STOP=1 -f "$migration"
    psql -v ON_ERROR_STOP=1 -c \
        "INSERT INTO public.schema_migrations (version) VALUES ('$version')"
done

echo "migrations complete"
