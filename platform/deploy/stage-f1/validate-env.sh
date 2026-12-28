#!/bin/sh
# Stage F1 — validación fail-closed de deploy/.env antes de levantar el stack.
#
# Rechaza la configuración si contiene placeholders sin reemplazar (REPLACE_WITH_*) o valores
# sabidamente inválidos (172.0.0.1 en PLATFORM_KNOWN_PROXIES, la plantilla a propósito inválida de
# env.stage-f1.example). Denegación por defecto: si algo no valida, el stack no arranca.
#
# Uso (obligatorio antes de `docker compose -f deploy/compose.stage.yml up -d`):
#   sh deploy/stage-f1/validate-env.sh [ruta-al-env]     # default: deploy/.env
#   sh deploy/stage-f1/validate-env.sh --self-test       # prueba los validadores de IP (fixtures)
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

validate_ipv4() {
    # IPv4 estricta: cuatro octetos 0-255. Retorna 0 si es válida.
    proxy=$1
    case "$proxy" in
        *.*.*.*) : ;;
        *) return 1 ;;
    esac
    o1=${proxy%%.*}
    rest=${proxy#*.}
    o2=${rest%%.*}
    rest=${rest#*.}
    o3=${rest%%.*}
    o4=${rest#*.}
    for octet in "$o1" "$o2" "$o3" "$o4"; do
        case "$octet" in
            ''|*[!0-9]*) return 1 ;;
        esac
        if [ "$octet" -gt 255 ] 2>/dev/null; then return 1; fi
    done
    case "$o4" in
        *.*) return 1 ;;
    esac
    return 0
}

validate_ipv6() {
    # IPv6 estructural: sólo dígitos hex y ':', '::' permitido a lo sumo una vez, cada grupo de
    # 1 a 4 dígitos hex. Rechaza la dirección no especificada '::' (no es una IP de proxy
    # utilizable), un ':' simple en los extremos, ':::' y más de un '::'. Con '::' el número de
    # grupos explícitos debe ser 1..7 (el '::' reemplaza al menos un grupo); sin '::' exactamente
    # 8. La forma IPv4-mapeada (::ffff:1.2.3.4) no se acepta: usar la IPv4 explícita o la forma
    # hex completa.
    addr=$1
    case "$addr" in
        ''|*[!0-9a-fA-F:]*) return 1 ;;
        '::') return 1 ;;
    esac

    # Un ':' simple en un extremo sólo es válido como parte de un '::' en ese mismo extremo.
    case "$addr" in
        :*|*:)
            case "$addr" in
                ::*|*::) : ;;
                *) return 1 ;;
            esac
            ;;
    esac

    has_compressed=0
    left=$addr
    right=''
    case "$addr" in
        *::*)
            has_compressed=1
            left=${addr%%::*}
            right=${addr#*::}
            # Un segundo '::' (o ':::' que deja otro '::') se rechaza abajo/normalmente; el
            # chequeo explícito mantiene el fallo cerrado aunque el resto parezca bien formado.
            case "$right" in
                *::*) return 1 ;;
            esac
            ;;
    esac

    left_count=$(count_hex_groups "$left") || return 1
    right_count=$(count_hex_groups "$right") || return 1
    total=$((left_count + right_count))

    if [ "$has_compressed" -eq 1 ]; then
        [ "$total" -ge 1 ] && [ "$total" -le 7 ] || return 1
    else
        [ "$total" -eq 8 ] || return 1
    fi
    return 0
}

count_hex_groups() {
    # Cuenta los grupos hex de una mitad de la dirección. Un grupo vacío dentro de la mitad es
    # un formato inválido (sólo el '::' que separa las mitades puede estar vacío).
    half=$1
    [ -z "$half" ] && { echo 0; return 0; }
    count=0
    rest=$half
    while [ -n "$rest" ]; do
        group=${rest%%:*}
        case "$group" in
            ''|?????*) return 1 ;;
        esac
        count=$((count + 1))
        case "$rest" in
            *:*) rest=${rest#*:} ;;
            *) rest='' ;;
        esac
    done
    echo "$count"
    return 0
}

# ---------------------------------------------------------------------------
# Self-test de los validadores de IP (--self-test).
#
# Verifica que validate_ipv4/validate_ipv6 aceptan y rechazan lo que dice
# FORWARDED_HEADERS.md, incluyendo IPv6 comprimida y loopback (::1). Se usa en
# CI y antes de un despliegue para asegurar que la guarda no se degrada:
#   sh deploy/stage-f1/validate-env.sh --self-test
# Sale 0 sólo si todos los fixtures pasan.
# ---------------------------------------------------------------------------
if [ "${1:-}" = "--self-test" ]; then
    selftest_failures=0

    expect_valid() {
        if "$@"; then
            echo "OK   : $*"
        else
            echo "FALLO: se esperaba válida: $*" >&2
            selftest_failures=$((selftest_failures + 1))
        fi
    }

    expect_invalid() {
        if "$@"; then
            echo "FALLO: se esperaba rechazada: $*" >&2
            selftest_failures=$((selftest_failures + 1))
        else
            echo "OK   : rechazada correctamente: $*"
        fi
    }

    # IPv4: válidas (incluye subredes privadas de Docker/Caddy, legítimas).
    expect_valid validate_ipv4 172.18.0.5
    expect_valid validate_ipv4 172.17.0.2
    expect_valid validate_ipv4 10.0.0.5
    expect_valid validate_ipv4 192.168.1.10
    expect_valid validate_ipv4 203.0.113.7

    # IPv4: rechazos explícitos de formato inválido.
    expect_invalid validate_ipv4 172.0.0.1.5
    expect_invalid validate_ipv4 256.1.1.1
    expect_invalid validate_ipv4 1.2.3
    expect_invalid validate_ipv4 1.2.3.4.5
    expect_invalid validate_ipv4 1.2.3.a
    expect_invalid validate_ipv4 ..4
    expect_invalid validate_ipv4 1..2.3

    # IPv6: válidas, incluida la forma comprimida y el loopback ::1.
    expect_valid validate_ipv6 ::1
    expect_valid validate_ipv6 fd00::5
    expect_valid validate_ipv6 fe80::1
    expect_valid validate_ipv6 2001:db8::10
    expect_valid validate_ipv6 2001:db8:0:0:0:0:2:1
    expect_valid validate_ipv6 0:0:0:0:0:0:0:1
    expect_valid validate_ipv6 fd12:3456:789a:bcde:f012:3456:789a:bcde
    expect_valid validate_ipv6 1:2:3:4:5:6:7::

    # IPv6: rechazos explícitos de formato inválido.
    expect_invalid validate_ipv6 ::
    expect_invalid validate_ipv6 :1:2:3:4:5:6:7
    expect_invalid validate_ipv6 1:2:3:4:5:6:7:
    expect_invalid validate_ipv6 1:2:3:4:5:6:7:8::
    expect_invalid validate_ipv6 fd00:::5
    expect_invalid validate_ipv6 12345::
    expect_invalid validate_ipv6 gg00::1
    expect_invalid validate_ipv6 1:2:3:4:5:6:7:8:9
    expect_invalid validate_ipv6 1:2:3
    expect_invalid validate_ipv6 1:2:3:4:5:6:7
    expect_invalid validate_ipv6 ::1::2
    expect_invalid validate_ipv6 ::ffff:1.2.3.4

    if [ "$selftest_failures" -gt 0 ]; then
        echo "Self-test fallido: $selftest_failures fixture(s)." >&2
        exit 1
    fi
    echo "Self-test OK: todos los fixtures de IP pasan."
    exit 0
fi

if [ ! -f "$ENV_FILE" ]; then
    fail "No existe $ENV_FILE. Copiar deploy/stage-f1/env.stage-f1.example y reemplazar CADA placeholder."
    echo "Validación fallida: 1 problema." >&2
    exit 1
fi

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
            *:*)
                # IPv6: validación estructural (grupos hex separados por ':', '::' permitido una
                # vez). El stage usa IPv4 de la red docker platform-edge, pero una red IPv6 es un
                # despliegue legítimo y no debe bloquearse.
                validate_ipv6 "$proxy" || fail "PLATFORM_KNOWN_PROXIES contiene '$proxy', que no es una IPv6 válida."
                ;;
            *)
                # IPv4 estricta: cuatro octetos 0-255.
                validate_ipv4 "$proxy" || fail "PLATFORM_KNOWN_PROXIES contiene '$proxy', que no es una IPv4 válida."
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
