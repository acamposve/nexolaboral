#!/bin/sh
#
# Creates the F0 API role. The role is deliberately not a table owner and has no BYPASSRLS.
# Passwords are supplied by the environment and never stored in the repository.

set -eu

: "${POSTGRES_USER:?POSTGRES_USER is required}"
: "${POSTGRES_DB:?POSTGRES_DB is required}"
: "${PLATFORM_APP_PASSWORD:?PLATFORM_APP_PASSWORD is required}"

psql -v ON_ERROR_STOP=1 \
    --username "$POSTGRES_USER" \
    --dbname "$POSTGRES_DB" \
    --set=app_password="$PLATFORM_APP_PASSWORD" \
    --set=db_name="$POSTGRES_DB" <<'SQL'
SELECT format('CREATE ROLE platform_app LOGIN PASSWORD %L', :'app_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'platform_app') \gexec

SELECT format('ALTER ROLE platform_app WITH LOGIN PASSWORD %L', :'app_password')
WHERE EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'platform_app') \gexec

GRANT CONNECT ON DATABASE :"db_name" TO platform_app;
SQL
