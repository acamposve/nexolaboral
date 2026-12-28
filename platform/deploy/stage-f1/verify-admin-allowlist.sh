#!/bin/sh
# Verificación viva de PLATFORM_ADMIN_ALLOWED_IPS en deploy/Caddyfile.stage.
#
# Levanta un upstream de prueba local, ejecuta la misma Caddyfile del stage en un contenedor
# (red host) y comprueba dos casos sin secretos:
#   1. allowlist que NO incluye la IP del cliente -> /v1/admin* responde 403;
#   2. allowlist que SÍ incluye la IP del cliente -> /v1/admin* alcanza el upstream (200).
#
# No usa operator tokens, contraseñas ni el stack de stage; sólo valida el control de borde.
# Requisitos: Docker, curl y python3. Uso: sh deploy/stage-f1/verify-admin-allowlist.sh

set -eu

ROOT_DIR=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd)
CADDY_IMAGE=${CADDY_IMAGE:-caddy:2.8.4-alpine}
CADDY_PORT=${CADDY_PORT:-18080}
STUB_PORT=${STUB_PORT:-8080}
CADDY_NAME="nexolaboral-allowlist-caddy-$$"
STUB_PID=""

cleanup() {
    if [ -n "$STUB_PID" ]; then
        kill "$STUB_PID" >/dev/null 2>&1 || true
    fi
    docker rm -f "$CADDY_NAME" >/dev/null 2>&1 || true
}
trap cleanup EXIT INT TERM

# Upstream mínimo: responde 200 a cualquier path, para distinguir "Caddy bloqueó" (403) de
# "la request llegó al API" (200 del stub). No representa al API real ni exige token.
python3 - "$STUB_PORT" <<'PY' &
import sys
from http.server import BaseHTTPRequestHandler, HTTPServer

class Handler(BaseHTTPRequestHandler):
    def do_GET(self):
        body = b'{"stub":true}'
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *_args):
        pass

HTTPServer(("127.0.0.1", int(sys.argv[1])), Handler).serve_forever()
PY
STUB_PID=$!

i=0
while [ "$i" -lt 100 ]; do
    if curl -fsS "http://127.0.0.1:$STUB_PORT/__ready" >/dev/null 2>&1; then
        break
    fi
    i=$((i + 1))
    sleep 0.1
done
if [ "$i" -ge 100 ]; then
    echo "ERROR: el upstream de prueba no arrancó en 127.0.0.1:$STUB_PORT." >&2
    exit 1
fi

start_caddy() {
    allowlist=$1
    docker rm -f "$CADDY_NAME" >/dev/null 2>&1 || true
    docker run -d \
        --name "$CADDY_NAME" \
        --network host \
        --add-host platform-api:127.0.0.1 \
        --add-host platform-dashboard:127.0.0.1 \
        -e PLATFORM_SITE_ADDRESS=":$CADDY_PORT" \
        -e PLATFORM_ADMIN_ALLOWED_IPS="$allowlist" \
        -v "$ROOT_DIR/deploy/Caddyfile.stage:/etc/caddy/Caddyfile:ro" \
        "$CADDY_IMAGE" caddy run --config /etc/caddy/Caddyfile --adapter caddyfile \
        >/dev/null

    i=0
    while [ "$i" -lt 100 ]; do
        if curl -fsS "http://127.0.0.1:$CADDY_PORT/health" >/dev/null 2>&1; then
            return 0
        fi
        i=$((i + 1))
        sleep 0.1
    done

    echo "ERROR: Caddy no arrancó con PLATFORM_ADMIN_ALLOWED_IPS='$allowlist'." >&2
    docker logs "$CADDY_NAME" >&2 || true
    return 1
}

admin_status() {
    curl -sS -o /dev/null -w '%{http_code}' "http://127.0.0.1:$CADDY_PORT/v1/admin/tenants"
}

start_caddy "203.0.113.10"
status=$(admin_status)
if [ "$status" != "403" ]; then
    echo "ERROR: /v1/admin* desde una IP no autorizada respondió $status (se esperaba 403)." >&2
    exit 1
fi
echo "OK: /v1/admin* desde IP no autorizada -> 403."

start_caddy "127.0.0.1"
status=$(admin_status)
if [ "$status" != "200" ]; then
    echo "ERROR: /v1/admin* desde la IP autorizada respondió $status (se esperaba 200 del upstream)." >&2
    exit 1
fi
echo "OK: /v1/admin* desde IP autorizada -> 200 (upstream de prueba)."
echo "Verificación de PLATFORM_ADMIN_ALLOWED_IPS OK."
