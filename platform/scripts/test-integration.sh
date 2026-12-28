#!/bin/sh
#
# Starts a disposable PostgreSQL 18 container, applies the role bootstrap and migrations, then
# runs the HTTP integration tests against the real API host and real database roles.
#
# Requirements: Docker and the .NET SDK. No host psql is required.

set -eu

ROOT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
cd "$ROOT_DIR"

CONTAINER="nexolaboral-platform-integration-$$"
PORT=${PLATFORM_TEST_DB_PORT:-55432}
DB_NAME=nexolaboral_platform
MIGRATOR_PASSWORD=integration-migrator-password
APP_PASSWORD=integration-app-password
ADMIN_PASSWORD=integration-admin-password
AUDITOR_PASSWORD=integration-auditor-password
OPERATOR_SECRET=integration-operator-secret-0123456789abcdef
SERVICE_SECRET=integration-service-secret-0123456789abcdef

cleanup() {
    docker rm -f "$CONTAINER" >/dev/null 2>&1 || true
}
trap cleanup EXIT INT TERM

docker run -d \
    --name "$CONTAINER" \
    -e POSTGRES_DB="$DB_NAME" \
    -e POSTGRES_USER=platform_migrator \
    -e POSTGRES_PASSWORD="$MIGRATOR_PASSWORD" \
    -e PLATFORM_APP_PASSWORD="$APP_PASSWORD" \
    -e PLATFORM_ADMIN_PASSWORD="$ADMIN_PASSWORD" \
    -e PLATFORM_AUDITOR_PASSWORD="$AUDITOR_PASSWORD" \
    -v "$ROOT_DIR/deploy/postgres/init:/docker-entrypoint-initdb.d:ro" \
    -v "$ROOT_DIR/db:/db:ro" \
    -v "$ROOT_DIR/scripts:/scripts:ro" \
    -p "127.0.0.1:$PORT:5432" \
    postgres:18-alpine >/dev/null

echo "waiting for PostgreSQL initialization..."
for _ in $(seq 1 90); do
    if docker logs "$CONTAINER" 2>&1 | grep -q "PostgreSQL init process complete"; then
        break
    fi
    sleep 1
done

for _ in $(seq 1 60); do
    if docker exec -e PGPASSWORD="$MIGRATOR_PASSWORD" "$CONTAINER" \
        psql -U platform_migrator -d "$DB_NAME" -tAc "SELECT 1" >/dev/null 2>&1; then
        break
    fi
    sleep 1
done

echo "applying roles and migrations..."
docker exec \
    -e PGHOST=127.0.0.1 \
    -e PGPORT=5432 \
    -e PGUSER=platform_migrator \
    -e PGPASSWORD="$MIGRATOR_PASSWORD" \
    -e PGDATABASE="$DB_NAME" \
    "$CONTAINER" sh /scripts/migrate.sh

echo "applying synthetic development seed..."
docker exec \
    -e PGPASSWORD="$MIGRATOR_PASSWORD" \
    "$CONTAINER" psql -U platform_migrator -d "$DB_NAME" -v ON_ERROR_STOP=1 \
    -f /db/dev/0001_smoke_data.sql >/dev/null

export PLATFORM_TEST_READ_CONNECTION="Host=127.0.0.1;Port=$PORT;Database=$DB_NAME;Username=platform_app;Password=$APP_PASSWORD;Timeout=5;Command Timeout=5"
export PLATFORM_TEST_ADMIN_CONNECTION="Host=127.0.0.1;Port=$PORT;Database=$DB_NAME;Username=platform_admin;Password=$ADMIN_PASSWORD;Timeout=5;Command Timeout=5"
export PLATFORM_TEST_AUDIT_CONNECTION="Host=127.0.0.1;Port=$PORT;Database=$DB_NAME;Username=platform_auditor;Password=$AUDITOR_PASSWORD;Timeout=5;Command Timeout=5"
export PLATFORM_TEST_MIGRATOR_CONNECTION="Host=127.0.0.1;Port=$PORT;Database=$DB_NAME;Username=platform_migrator;Password=$MIGRATOR_PASSWORD;Timeout=5;Command Timeout=5"
export PLATFORM_TEST_OPERATOR_SECRET="$OPERATOR_SECRET"
export PLATFORM_TEST_SERVICE_TOKEN_SECRET="$SERVICE_SECRET"

dotnet test \
    tests/NexoLaboral.Platform.Api.IntegrationTests/NexoLaboral.Platform.Api.IntegrationTests.csproj \
    -c Release \
    --filter "Category=Integration" \
    --logger "console;verbosity=minimal"
