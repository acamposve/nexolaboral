#!/bin/sh
# Stage F1 — validación fail-closed de deploy/.env antes de levantar el stack.
#
# Rechaza la configuración si contiene placeholders sin reemplazar (REPLACE_WITH_*) o valores
# sabidamente inválidos (172.0.0.1 en PLATFORM_KNOWN_PROXIES, la plantilla a propósito inválida de
# env.stage-f1.example). Denegación por defecto: si algo no valida, el stack no arranca.
#
# Uso (obligatorio antes de `docker compose -f deploy/compose.stage.yml up -d`):
#   sh deploy/stage-f1/validate-env.sh [ruta-al-env]     # default: deploy/.env
#
# Sale 0 sólo si todo valida; en otro caso imprime cada problema y sale 1.

set -u

ENV_FILE="${1:-deploy/.env}"
problems=0

fail() {
    echo "ERROR: $1" >&2
    problems=$((problems + 1))
}

if [ "$(id -u)" -eq 0 ]; then
    echo "Nota: ejecutar como root no es necesario; este script sólo lee ${ENV_FILE}." >&2
fi

if [ ! -f "$ENV_FILE" ]; then
    fail "No existe $ENV_FILE. Copiar deploy/stage-f1/env.stage-f1.example y reemplazar CADA placeholder."
    echo "Validación fallida: 1 problema." >&2
    exit 1
fi

# Variables obligatorias (el compose también las exige con :?, aquí se reportan todas juntas).
required_vars="
PLATFORM_DB_PASSWORD
PLATFORM_APP_PASSWORD
PLATFORM_ADMIN_PASSWORD
PLATFORM_AUDITOR_PASSWORD
PLATFORM_OPERATOR_TOKEN_SECRET
AVILA_SERVICE_TOKEN_SECRET
BPLABORAL_SERVICE_TOKEN_SECRET
CONVENCIONES_SERVICE_TOKEN_SECRET
PLATFORM_KNOWN_PROXIES
PLATFORM_COMMIT
"

get_var() {
    # Extrae el valor de VAR del env file (última asignación gana, sin evaluar contenido).
    sed -n "s/^$1=//p" "$ENV_FILE" | tail -n 1
}

for var in $required_vars; do
    value=$(get_var "$var")
    if [ -z "$value" ]; then
        fail "$var no está definida o quedó vacía en $ENV_FILE."
        continue
    fi
    case "$value" in
        REPLACE_WITH_*|*REPLACE_WITH_*)
            fail "$var todavía contiene un placeholder (REPLACE_WITH_*). Generar el valor real (p. ej. openssl rand -base64 32) antes de levantar el stack."
            ;;
    esac
done

# PLATFORM_KNOWN_PROXIES: sólo IPs explícitas separadas por coma (FORWARDED_HEADERS.md).
known_proxies=$(get_var PLATFORM_KNOWN_PROXIES)
if [ -n "$known_proxies" ] && [ "${known_proxies#*REPLACE_WITH_}" = "$known_proxies" ]; then
    if [ "$known_proxies" = "172.0.0.1" ]; then
        fail "PLATFORM_KNOWN_PROXIES sigue con el placeholder inválido 172.0.0.1 de la plantilla. Poner la IP real del contenedor platform-edge en la red platform-edge (docker inspect; ver deploy/stage-f1/FORWARDED_HEADERS.md)."
    fi
    oldIFS=$IFS
    IFS=','
    for proxy in $known_proxies; do
        proxy=$(printf '%s' "$proxy" | tr -d ' ')
        [ -z "$proxy" ] && continue
        case "$proxy" in
            0.0.0.0|0.0.0.0/0|*/*|*.*.*.*.*)
                fail "PLATFORM_KNOWN_PROXIES contiene '$proxy': no se permiten rangos, wildcards ni valores malformados; sólo IPs explícitas."
                ;;
            *)
                # IPv4 estricta: cuatro octetos 0-255.
                octet_ok=1
                o1=""; o2=""; o3=""; o4=""
                case "$proxy" in
                    *.*.*.*) : ;;
                    *) octet_ok=0 ;;
                esac
                if [ "$octet_ok" -eq 1 ]; then
                    o1=${proxy%%.*}
                    rest=${proxy#*.}
                    o2=${rest%%.*}
                    rest=${rest#*.}
                    o3=${rest%%.*}
                    o4=${rest#*.}
                    for octet in "$o1" "$o2" "$o3" "$o4"; do
                        case "$octet" in
                            ''|*[!0-9]*) octet_ok=0; break ;;
                        esac
                        if [ "$octet" -gt 255 ] 2>/dev/null; then octet_ok=0; break; fi
                    done
                    case "$o4" in
                        *.*) octet_ok=0 ;;
                    esac
                fi
                if [ "$octet_ok" -ne 1 ]; then
                    fail "PLATFORM_KNOWN_PROXIES contiene '$proxy', que no es una IPv4 válida."
                fi
                ;;
        esac
    done
    IFS=$oldIFS
fi

# Secretos con longitud mínima razonable (los tokens se firman con HMAC; 32 bytes recomendados).
for var in PLATFORM_OPERATOR_TOKEN_SECRET AVILA_SERVICE_TOKEN_SECRET BPLABORAL_SERVICE_TOKEN_SECRET CONVENCIONES_SERVICE_TOKEN_SECRET; do
    value=$(get_var "$var")
    if [ -n "$value" ] && [ "${value#*REPLACE_WITH_}" = "$value" ] && [ "${#value}" -lt 32 ]; then
        fail "$var es demasiado corta (${#value} caracteres); usar al menos 32 bytes (openssl rand -base64 32)."
    fi
done

# PLATFORM_COMMIT: la auditoría de /version debe poder rastrear el despliegue.
commit=$(get_var PLATFORM_COMMIT)
if [ -n "$commit" ] && [ "${commit#REPLACE_WITH_}" = "$commit" ] && [ "$commit" = "unknown" ]; then
    echo "ADVERTENCIA: PLATFORM_COMMIT=unknown; /version no podrá rastrear el despliegue." >&2
fi

if [ "$problems" -gt 0 ]; then
    echo "Validación fallida: $problems problema(s) en $ENV_FILE. Corregir antes de levantar el stack de F1." >&2
    exit 1
fi

echo "OK: $ENV_FILE valida para stage F1 (sin placeholders, KnownProxies explícito)."
