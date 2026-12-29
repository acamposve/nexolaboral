# F1 — Runbook de smoke en stage (droplet único con Caddy)

**Estado:** runbook operativo; **no ejecutado todavía en el droplet real**. Este documento fija
los pasos exactos y la evidencia esperada. La ejecución y la evidencia se adjuntan al PR de
admisión correspondiente (ver `docs/F1_STAGE_ADMISSION_CHECKLIST.md`).

**Alcance:** el stack de plataforma de `deploy/compose.stage.yml` (`platform-postgres`,
`platform-migrator`, `platform-api`, `platform-dashboard`, `platform-edge`) en un único droplet,
con Caddy (`platform-edge`) como único punto de entrada. Las apps consumen la plataforma sólo por
HTTP (`POST /v1/entitlements/evaluate`); no hay tablas compartidas ni FKs entre apps
(`CONSTITUTION.md`, ADR-002, `docs/DB_ROLES.md`).

**Fuera de alcance:** consolidar las apps en el droplet (ver
`docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md`) y cualquier cambio en `convencion-aspire-ai`,
`bp-laboral` o `avila-erp`. Los pasos de §6 se ejecutan **contra** esas apps tal como están en su
`main`, sin modificarlas.

Reglas para la evidencia:

- Capturar **sólo** status HTTP, headers `X-Correlation-ID`, `source`/`reason` y timestamps.
  Nunca pegar tokens, headers `Authorization`, secretos de `deploy/.env` ni datos de clientes.
- Cada paso tiene un criterio de aprobación binario. Un paso que no cumple su criterio detiene el
  runbook (fail-closed): no se continúa a la siguiente sección.
- Usar un `X-Correlation-ID` propio y reconocible por corrida, p. ej. `smoke-f1-<fecha>-<n>`.

---

## 0. Variables de la sesión del operador

En la máquina del operador (IP de egreso **incluida** en `PLATFORM_ADMIN_ALLOWED_IPS`):

```bash
export STAGE=https://<PLATFORM_SITE_ADDRESS>     # host real con TLS de Caddy
export RUN=smoke-f1-$(date -u +%Y%m%dT%H%M%SZ)  # prefijo de correlación de esta corrida
```

Tokens (puente F0, ADR-001). Se acuñan **en el droplet** leyendo el secreto del entorno; nunca
se pasa el secreto por línea de comandos ni se guarda en el historial:

```bash
# En el droplet, con deploy/.env cargado en el entorno del shell:
PLATFORM_OPERATOR_TOKEN_SECRET="$PLATFORM_OPERATOR_TOKEN_SECRET" \
  python3 scripts/dev/mint-operator-token.py --subject <operador> --scope platform.admin --ttl-seconds 900

PLATFORM_SERVICE_TOKEN_SECRET="$CONVENCIONES_SERVICE_TOKEN_SECRET" \
  python3 scripts/dev/mint-service-token.py --app convenciones --tenant <TENANT_UUID> --ttl-seconds 900
```

Trasladar los valores a `OP_TOKEN` y `SVC_TOKEN` en la sesión del operador por un canal seguro.
Ambos expiran en ≤ 900 s (`Platform__ServiceTokens__MaxLifetimeSeconds`); si un paso devuelve
`401` inesperado, re-acuñar antes de diagnosticar otra causa.

---

## 1. Precondiciones del droplet

| # | Paso | Comando | Criterio |
|---|---|---|---|
| 1.1 | Guarda de entorno | `sh deploy/stage-f1/validate-env.sh` | Imprime `OK`; ningún `REPLACE_WITH_*` ni `172.0.0.1` |
| 1.2 | Self-test de la guarda | `bash deploy/stage-f1/validate-env.sh --self-test` | Todas las fixtures pasan |
| 1.3 | Compose renderiza | `docker compose -f deploy/compose.stage.yml config --quiet` | Exit 0 |
| 1.4 | Caddyfile válida con el entorno real | `docker compose -f deploy/compose.stage.yml run --rm --no-deps platform-edge caddy validate --config /etc/caddy/Caddyfile --adapter caddyfile` | `Valid configuration` |
| 1.5 | Stack arriba | `docker compose -f deploy/compose.stage.yml up -d` y `docker compose -f deploy/compose.stage.yml ps` | Todos `healthy`/`running`; sólo `platform-edge` publica `80`/`443` |
| 1.6 | Postgres no expuesto | `ss -ltnp \| grep -E ':5432\b'` en el droplet | Sin listener público en 5432 |
| 1.7 | Migraciones | `scripts/migrate.sh` (perfil migrador) | Sin pendientes |
| 1.8 | Health por Caddy | `curl -sS -o /dev/null -w '%{http_code}\n' $STAGE/health/ready` | `200` |
| 1.9 | Versión desplegada | `curl -sS $STAGE/version` | `commit` = `PLATFORM_COMMIT` = SHA desplegado |
| 1.10 | Headers de seguridad | `curl -sSI $STAGE/health` | `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `Strict-Transport-Security`; sin `Server` |

---

## 2. Allowlist admin en el borde (`/v1/admin*`)

Caddy compara el **IP real del socket** contra `PLATFORM_ADMIN_ALLOWED_IPS` (no un
`X-Forwarded-For` del cliente). Lista vacía ⇒ todo admin denegado; entrada inválida ⇒ Caddy no
carga la configuración (paso 1.4).

| # | Paso | Comando | Criterio |
|---|---|---|---|
| 2.1 | IP **no** autorizada (otra red: hotspot, runner CI, VM efímera) | `curl -sS -o /dev/null -w '%{http_code}\n' $STAGE/v1/admin/tenants` | `403` del borde (cuerpo vacío; la request no llega al API) |
| 2.2 | IP no autorizada con XFF falsificado | `curl -sS -o /dev/null -w '%{http_code}\n' -H 'X-Forwarded-For: <IP_autorizada>' $STAGE/v1/admin/tenants` | Sigue `403` |
| 2.3 | IP no autorizada con token válido | igual que 2.1 con `-H "Authorization: Bearer $OP_TOKEN"` | Sigue `403` (el borde decide antes que el token) |
| 2.4 | IP autorizada sin token | `curl -sS -o /dev/null -w '%{http_code}\n' $STAGE/v1/admin/tenants` | `401` (llegó al API; **no** `403`) |
| 2.5 | IP autorizada con operator token | `curl -sS -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer $OP_TOKEN" $STAGE/v1/admin/tenants` | `200` |
| 2.6 | Rutas no admin no están restringidas | desde la IP de 2.1: `curl -sS -o /dev/null -w '%{http_code}\n' $STAGE/health` | `200` |
| 2.7 | Evidencia automatizada | `sh deploy/stage-f1/verify-admin-allowlist.sh` (local o CI) | 403 desde IP no permitida y 200 desde IP autorizada |

Si 2.4 devuelve `403`, la IP del operador no está en la allowlist: corregir `deploy/.env` y
recrear sólo el borde (`docker compose -f deploy/compose.stage.yml up -d platform-edge`).
Nunca "abrir" la allowlist con `0.0.0.0/0`: `validate-env.sh` lo rechaza.

---

## 3. `X-Correlation-ID` extremo a extremo

Contrato (`src/platform-api/CorrelationIdMiddleware.cs`): ausente ⇒ se genera (32 hex);
presente y válido (1–128 chars de `[A-Za-z0-9._:-]`, un solo valor) ⇒ se respeta y se devuelve;
presente e inválido ⇒ `400 invalid_correlation_id` con un id nuevo en la respuesta. Caddy no lo
quita ni lo reescribe.

| # | Paso | Comando | Criterio |
|---|---|---|---|
| 3.1 | Ausente | `curl -sSI $STAGE/version \| grep -i x-correlation-id` | Presente, 32 hex |
| 3.2 | Válido, a través de Caddy | `curl -sSI -H "X-Correlation-ID: $RUN-3.2" $STAGE/version \| grep -i x-correlation-id` | Eco exacto `$RUN-3.2` |
| 3.3 | Inválido (carácter) | `curl -sS -w '\n%{http_code}\n' -H 'X-Correlation-ID: bad value!' $STAGE/version` | `400`, `code: invalid_correlation_id`; header de respuesta con id nuevo |
| 3.4 | Inválido (dos valores) | `curl -sS -o /dev/null -w '%{http_code}\n' -H "X-Correlation-ID: a" -H "X-Correlation-ID: b" $STAGE/version` | `400` |
| 3.5 | Inválido (129 chars) | `curl -sS -o /dev/null -w '%{http_code}\n' -H "X-Correlation-ID: $(printf 'a%.0s' $(seq 129))" $STAGE/version` | `400` |
| 3.6 | Persistido en auditoría | Una mutación admin con `X-Correlation-ID: $RUN-3.6` (p. ej. el kill switch de §4.1) y luego `GET $STAGE/v1/admin/changes` | La fila del cambio tiene `correlation_id = $RUN-3.6` |
| 3.7 | Propagado por las apps | En los logs del worker de Convenciones (§4) y de las apps (§6) | Ids `conv-worker-<uuid>` / `avila-<uuid>`; el header llega al API (respuesta lo devuelve) |

---

## 4. Kill switch sin caché en `convenciones.worker.process`

Contrato (ADR-003, `docs/SDK_INTEGRATION_CONTRACT.md`): la evaluación aplica primero el kill
switch (`*`, app `convenciones` o capability). Una decisión con `source: "kill_switch"` **o**
`reason: "kill_switch_active"` nunca se cachea en el SDK (.NET ni TS) ni en el gate del worker.
Las decisiones **permitidas** sí se cachean hasta `CacheTtlSeconds` (default 30 s, máximo 60 s)
por `(app, tenant, capability)`.

Consecuencia operativa que este runbook mide explícitamente:

- **Activar** el kill switch puede tardar hasta el TTL de una decisión permitida ya cacheada
  en cada proceso (≤ 30 s por defecto, ≤ 60 s como techo).
- **Desactivar** el kill switch se refleja en la **siguiente** evaluación (no hay decisión
  denegada cacheada que esperar).

Precondición: §1–§3 en verde; tenant con mapeo 1:1 a la `company` piloto, feature definition,
plan entitlement, tenant entitlement y flag de `convenciones.worker.process` provisionados
(`deploy/stage-f1/SMOKE_CHECKLIST.md` §1 y §3). Worker de Convenciones con
`Platform__Entitlements__BaseUrl=$STAGE`, `ServiceTokenFile` apuntando a `SVC_TOKEN`,
`Worker__RequireScope=true` y la `company` piloto.

Llamadas base:

```bash
eval_worker() {   # evalúa la capability del worker con el service token
  curl -sS -H "Authorization: Bearer $SVC_TOKEN" -H "X-Correlation-ID: $RUN-$1" \
       -H 'Content-Type: application/json' \
       -d '{"capabilities":["convenciones.worker.process"]}' \
       "$STAGE/v1/entitlements/evaluate"
}
kill_switch() {   # $1=key  $2=true|false  $3=paso
  curl -sS -X PUT -H "Authorization: Bearer $OP_TOKEN" -H "X-Correlation-ID: $RUN-$3" \
       -H "Idempotency-Key: $RUN-$3" -H 'Content-Type: application/json' \
       -d "{\"enabled\":$2,\"reason\":\"F1 smoke $RUN paso $3\"}" \
       "$STAGE/v1/admin/kill-switches/$1"
}
```

| # | Paso | Acción | Criterio |
|---|---|---|---|
| 4.1 | Línea base | `eval_worker 4.1` | `allowed: true`, `source` ≠ `kill_switch`; `tenantId`/`appKey` resueltos del token (el cuerpo no lleva tenant) |
| 4.2 | Activar a nivel capability | `kill_switch convenciones.worker.process true 4.2` | `200`; aparece en `/v1/admin/changes` con `correlation_id = $RUN-4.2` |
| 4.3 | Efecto inmediato en el API | `eval_worker 4.3` | `allowed: false`, `source: "kill_switch"`, `reason: "kill_switch_active"` |
| 4.4 | El API no cachea | Repetir `eval_worker 4.4a` … `4.4c` en 5 s | Las tres denegadas por kill switch |
| 4.5 | Worker deja de reclamar | Logs del worker durante `CacheTtlSeconds + 10 s` | A partir de, como máximo, el TTL: denegación con `source=kill_switch`, correlación `conv-worker-<uuid>`, **sin** `processing.started`, sin fila de intento nueva. Anotar el tiempo hasta la primera denegación (debe ser ≤ TTL configurado) |
| 4.6 | Desactivar | `kill_switch convenciones.worker.process false 4.6` | `200` |
| 4.7 | Sin caché del freno en SDK/worker | `eval_worker 4.7` inmediatamente; logs del worker en el siguiente ciclo de poll | API `allowed: true` en la primera llamada; el worker vuelve a reclamar en su **siguiente** ciclo, sin esperar TTL |
| 4.8 | Niveles app y global | Repetir 4.2–4.7 con la key `convenciones` y luego `*` | Mismo resultado; con `*` todas las apps quedan denegadas mientras esté activo (coordinar ventana) |
| 4.9 | Estado final | `GET $STAGE/v1/admin/kill-switches` | Los tres niveles `enabled: false` (o el estado que el owner indique, con su `reason`) |

Notas:

- El worker limita (throttle) a un log por minuto las denegaciones idénticas repetidas: en 4.5
  basta con la primera denegación y la ausencia de claims; no esperar un log por ciclo.
- El kill switch de plataforma frena **claims de procesamiento**; la recuperación de leases y los
  sweepers de retención siguen bajo `Worker__Enabled` (riesgo aceptado en Convenciones PR #175).
- Si en 4.7 el worker **no** retoma en el siguiente ciclo y el API ya dice `allowed: true`, es un
  defecto de caché del freno: detener el runbook y abrir incidente con los correlation ids.

---

## 5. Fail-closed del lado app

| # | Paso | Acción | Criterio |
|---|---|---|---|
| 5.1 | Token vencido | Dejar expirar `SVC_TOKEN` (o usar uno de otra app) y `eval_worker 5.1` | `401`; el worker no reclama y no cachea el fallo |
| 5.2 | App no mapeada | Token de un tenant sin mapeo a `convenciones` | `403 tenant_app_not_mapped`; worker no reclama |
| 5.3 | Plataforma no disponible | `docker compose -f deploy/compose.stage.yml stop platform-api` durante ≤ 1 ciclo; luego `start` | Caddy `502`; el worker deniega `fail_closed` sin claims; al volver, retoma en el siguiente ciclo |

---

## 6. `DisabledCommandEntitlementGuard` no aplica con `Enabled=true` (Ávila)

Ávila (`avila-erp`, `main`) registra `ICommandEntitlementGuard` así
(`src/Avila.Api/Tenancy/TenancyServiceCollectionExtensions.cs`): si el gate está habilitado
(`Platform:Entitlements:Enabled=true` con configuración válida) usa
`PlatformCommandEntitlementGuard`; en otro caso usa `DisabledCommandEntitlementGuard`, que
**permite** con `source: "disabled"` y `reason: "platform_entitlements_disabled"`. Con
`Enabled=true` y configuración incompleta, `PlatformEntitlementsPolicy.Validate` falla el arranque.
Este paso prueba que en stage, con la integración encendida, el guard permisivo **no** está activo.

Ávila no tiene todavía imagen ni servicio en el droplet; el paso se ejecuta con Ávila corriendo
donde el owner lo despliegue, apuntando a `$STAGE`. No se modifica `avila-erp`.

Precondición: tenant `avila` mapeado, capability `avila.sales.command` provisionada y concedida,
service token `v1.*` para `("avila", tenant)` en `ServiceTokenFile`, y:

```text
Platform__Entitlements__Enabled=true
Platform__Entitlements__BaseUrl=$STAGE
Platform__Entitlements__AppKey=avila
Platform__Entitlements__ServiceTokenFile=/run/secrets/avila_service_token
```

| # | Paso | Acción | Criterio |
|---|---|---|---|
| 6.1 | Arranque con config incompleta | Arrancar con `Enabled=true` y sin `BaseUrl` (o sin token) | El proceso **no** arranca (falla `PlatformEntitlementsPolicy.Validate`); nunca cae al guard permisivo |
| 6.2 | Arranque válido | Configuración completa | Arranca; el API de plataforma recibe evaluaciones con `X-Correlation-ID` `avila-<uuid>` o el de la request |
| 6.3 | Kill switch `avila` activo | `kill_switch avila true 6.3`, esperar ≤ TTL y enviar una mutación con sesión válida a `/api/v1/sales/...` con `X-Correlation-ID: $RUN-6.3` | `403` con `error: PLATFORM_ENTITLEMENT_DENIED`, `capability: avila.sales.command`, `source: kill_switch`, `correlationId: $RUN-6.3`. **Si responde 2xx o cualquier `source: "disabled"`, el `DisabledCommandEntitlementGuard` está activo: fallo bloqueante** |
| 6.4 | Capability no concedida | Revocar el tenant entitlement de `avila.sales.command` (con kill switch apagado) | `403 PLATFORM_ENTITLEMENT_DENIED` con `source` distinto de `disabled` |
| 6.5 | Restaurar | `kill_switch avila false 6.5` y re-conceder | La siguiente mutación vuelve a evaluar y se permite (sin esperar TTL tras apagar el kill switch) |
| 6.6 | Control negativo | En un entorno no-stage con `Enabled=false` | Mutación permitida con comportamiento previo a F1; ninguna request sale hacia la plataforma |

Evidencia automatizada existente (en `avila-erp`, sin cambios aquí):
`tests/Avila.UnitTests/PlatformEntitlementGateTests.cs`
(`Disabled_guard_allows_and_preserves_existing_behaviour`,
`Command_guard_propagates_correlation_and_denial`,
`Policy_rejects_incomplete_enabled_configuration_and_accepts_valid`). Falta un test que afirme
directamente que la resolución DI con `Enabled=true` devuelve `PlatformCommandEntitlementGuard`;
queda como pendiente en `docs/F0_13_RISKS_AND_LIMITATIONS.md`, y el paso 6.3 lo cubre en stage.

---

## 7. Cierre

- [ ] §1–§6 en verde, con correlation ids y timestamps de cada paso.
- [ ] Tiempos medidos en 4.5 (activación ≤ TTL) y 4.7 (desactivación en el siguiente ciclo).
- [ ] Kill switches en el estado final acordado con el owner (§4.9).
- [ ] Tokens de la sesión vencidos o descartados; historial del shell sin secretos.
- [ ] Evidencia adjunta al PR de admisión; checkboxes de `deploy/stage-f1/SMOKE_CHECKLIST.md`
      marcados con referencia a este runbook.

Rollback: un fallo en §2 se corrige sólo en `deploy/.env` + `up -d platform-edge`. Un fallo en
§4–§6 deja el kill switch correspondiente **activo** (freno puesto) hasta resolverlo; nunca se
"resuelve" desactivando el gate en la app.
