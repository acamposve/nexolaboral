#!/bin/sh
#
# Creates the runtime roles with LOGIN and secrets supplied by the environment. The role model is
# documented in docs/DB_ROLES.md. No password is stored in the repository.
#
# platform_audit_writer is a NOLOGIN grant group created by db/roles.sql; platform_admin inherits
# its INSERT privilege on the append-only audit table.

set -eu

: "${POSTGRES_USER:?POSTGRES_USER is required}"
: "${POSTGRES_DB:?POSTGRES_DB is required}"
: "${PLATFORM_APP_PASSWORD:?PLATFORM_APP_PASSWORD is required}"
: "${PLATFORM_ADMIN_PASSWORD:?PLATFORM_ADMIN_PASSWORD is required}"
: "${PLATFORM_AUDITOR_PASSWORD:?PLATFORM_AUDITOR_PASSWORD is required}"

create_or_update_role() {
    role="$1"
    password="$2"

    psql -v ON_ERROR_STOP=1 \
        --username "$POSTGRES_USER" \
        --dbname "$POSTGRES_DB" \
        --set=role="$role" \
        --set=app_password="$password" <<'SQL'
SELECT format('CREATE ROLE %I LOGIN PASSWORD %L', :'role', :'app_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'role') \gexec

SELECT format('ALTER ROLE %I WITH LOGIN PASSWORD %L', :'role', :'app_password')
WHERE EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'role') \gexec
SQL
}

create_or_update_role platform_app "$PLATFORM_APP_PASSWORD"
create_or_update_role platform_admin "$PLATFORM_ADMIN_PASSWORD"
create_or_update_role platform_auditor "$PLATFORM_AUDITOR_PASSWORD"

psql -v ON_ERROR_STOP=1 \
    --username "$POSTGRES_USER" \
    --dbname "$POSTGRES_DB" \
    --set=db_name="$POSTGRES_DB" <<'SQL'
GRANT CONNECT ON DATABASE :"db_name" TO platform_app, platform_admin, platform_auditor;
SQL
