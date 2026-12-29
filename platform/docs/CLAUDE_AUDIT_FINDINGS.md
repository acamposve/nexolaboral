# Hallazgos de auditoría Claude — remediación F0.11

- **Commit auditado:** `07803ea` (PR #12, `chore/f1-claude-audit-pack-and-stage-prep`).
- **Remediación:** PR #13 (`fix/f1-claude-audit-remediation`), **mergeado en `main`** con merge
  commit `518d3f8`; CI 8/8 en el HEAD final del PR.
- **Cierre documental:** PR #14 (`feat/f1-stage-dry-run-and-convenciones-handoff`).
- **Fecha:** 2026-12-28.
- **Alcance:** control plane `nexolaboral-platform` (API, SDKs, borde Caddy, guarda de stage,
  contrato OpenAPI y roles PostgreSQL). No se modifican `CONSTITUTION.md` ni ADR-001..ADR-004,
  ni los repositorios `avila-erp`, `bp-laboral` y `convencion-aspire-ai`.

## Resumen

| ID | Severidad | Hallazgo | Estado | Evidencia principal |
|---|---|---|---|---|
| H-01 | Alta | `ForwardedHeadersOptions` se configuraba después de `builder.Build()` y las entradas de `KnownProxies` inválidas se ignoraban en silencio | **Resuelto** | `src/platform-api/Program.cs`, `ForwardedHeadersIntegrationTests` |
| H-02 | Alta | La caché de los SDKs scopeaba sólo por capability, no por `(app, tenant)` | **Resuelto** | `sdk/typescript/entitlements-client.ts`, `EntitlementsClient.cs`, tests de dos tenants/apps |
| H-03 | Media | `feature_definitions` no se filtraba por la app del token; los kill switches de app no seguían a la app dueña | **Resuelto** | `PostgresEntitlementStore.cs`, `EntitlementEvaluator.cs`, test de token cruzado |
| H-04 | Media | El API no exponía `source`; el SDK invalidaba por `source` sin contrato OpenAPI | **Resuelto** | `EntitlementDecision` + OpenAPI + SDKs + tests de kill switch |
| H-05 | Media | `/v1/admin*` no estaba restringido en el borde | **Resuelto** | `deploy/Caddyfile.stage` (`remote_ip` + `PLATFORM_ADMIN_ALLOWED_IPS`) |
| H-06 | Baja | `validate_ipv6` aceptaba `::`, `:` simple en extremos y contaba mal los grupos con `::` | **Resuelto** | `deploy/stage-f1/validate-env.sh --self-test` (31 fixtures) |
| H-07 | Baja | OpenAPI no documentaba `429` ni códigos de error ausentes | **Resuelto** | `docs/openapi/platform-api.v1.yaml` |
| H-08 | Baja | `42501` y errores no transitorios se reportaban como `503 database_unavailable` | **Resuelto** | `DatabaseFailures.cs`, endpoints, tests unitarios |
| H-09 | Baja | `RateLimiting:Enabled` se ignoraba y no había partición por IP para el 401 | **Resuelto** | `PlatformRateLimiting.cs`, `Program.cs`, tests de integración |

**Cierre:** los nueve hallazgos H-01..H-09 quedaron resueltos en el PR #13 (mergeado en `main`
como `518d3f8`); PR #14 no cambia la remediación, sólo agrega la verificación de borde de
`PLATFORM_ADMIN_ALLOWED_IPS`, materializa el test de idempotencia expirada que F0.3 ya citaba y
cierra la documentación de las tres discrepancias de abajo.

## Hallazgos detallados

### H-01 — KnownProxies y arranque (Alta)

`Program.cs` ahora parsea `ForwardedHeaders:KnownProxies` **antes** de `builder.Build()` y registra
`Configure<ForwardedHeadersOptions>` en ese punto. Una entrada que no sea una IP explícita (o una
lista configurada sin ninguna IP) lanza `InvalidOperationException` con el prefijo
`CONFIG_FORWARDED_HEADERS_INVALID` y el proceso no arranca. Se limpian `KnownProxies` y
`KnownIPNetworks` antes de agregar las IPs configuradas, de modo que sólo se confía en la lista
explícita (no en redes loopback por defecto). `UseForwardedHeaders()` se agrega después de Build,
sólo cuando hay proxies configurados.

Cobertura en `tests/NexoLaboral.Platform.Api.IntegrationTests/ForwardedHeadersIntegrationTests.cs`:

- un emisor incluido en `KnownProxies` ve cambiar la partición de rate limiting por
  `X-Forwarded-For`;
- un emisor que no está en `KnownProxies` ve ignorar su `X-Forwarded-For` y comparte la partición
  del socket;
- una entrada inválida de `KnownProxies` falla el arranque.

Los tests usan la variable de entorno `ForwardedHeaders__KnownProxies` porque el arranque lee la
configuración antes de `builder.Build()`; en stage el compose ya inyecta esa variable.

### H-02 — Clave de caché multi-tenant (Alta)

Ambos SDKs derivan la clave de caché de `(app, tenant, capability)`. `app` y `tenant` se leen del
payload del service token vigente (`v1.<payload>.<firma>`), sólo para particionar la caché local;
la firma la valida el API. Si el payload no se puede leer, se usa el token completo como scope para
que dos credenciales distintas nunca compartan una decisión. La rotación de token del mismo
`(app, tenant)` conserva el cache; un cambio de tenant o de app no.

Tests agregados:

- TypeScript: dos tenants con la misma capability no comparten caché; dos apps no comparten caché.
- .NET: equivalentes (`Evaluate_scopes_cache_by_tenant_from_the_current_token`,
  `Evaluate_scopes_cache_by_app_from_the_current_token`).

**Diseño aceptado:** el SDK no verifica la firma del token para construir la clave de caché; un
token inválido produce 401 en el API y no se cachea. Usar el payload no verificado como scope local
no concede permisos ni evita la validación del servidor.

### H-03 — Feature definitions por app y kill switch del dueño (Media)

`PostgresEntitlementStore.LoadFactsAsync` ahora:

- resuelve la feature dueña (`owner_fd`) y la app dueña (`owner_app`), y sólo une la definición
  operable (`fd`) cuando `owner_app.key = @app_key`;
- marca `FeatureAppMismatch` cuando la capability existe pero pertenece a otra app;
- evalúa los kill switches de app contra `owner_app.key`, no contra la app del token;
- devuelve razones estables distintas: `feature_app_mismatch` y `feature_definition_missing`.

El kill switch global `*` y el de capability siguen aplicando según ADR-003. El test de integración
crea una capability de `bplaboral`, la evalúa con un token `avila` (mismatch), comprueba que un kill
switch de `avila` no la corta y que uno de `bplaboral` sí la corta con `kill_switch_active` /
`source: kill_switch`. `feature_app_mismatch` se agregó al enum del contrato OpenAPI.

### H-04 — `source` y invalidación de kill switch (Media)

El contrato `EntitlementDecision` del API ahora incluye `source` (obligatorio en OpenAPI) y
`DecisionSources.For` produce los mismos valores que ya usaba el panel administrativo. Los SDKs
reconocen el kill switch si `source == "kill_switch"` **o** `reason == "kill_switch_active"`, y en
ambos casos no cachean la decisión. Se agregan tests que cubren el caso en que sólo llega el
`reason` (por ejemplo un cliente/servidor desalineado antiguo). El stub de .NET y el mock de
TypeScript se alinearon con el esquema OpenAPI actualizado.

**Aceptado/diferido:** no existe un pipeline de generación de clientes desde OpenAPI; los SDKs se
mantienen alineados a mano y los tests de contrato cubren `source`, `reason`, `kill_switch` y
`fail_closed`. Incorporar generación automática de stubs queda como pendiente de F1/F2.

### H-05 — `/v1/admin*` restringido en Caddy (Media)

`deploy/Caddyfile.stage` agrega un `handle @admin` con matcher
`path /v1/admin*` y `remote_ip {$PLATFORM_ADMIN_ALLOWED_IPS:127.0.0.1 ::1}`. El valor por defecto es
loopback; el operador debe agregar sus IP de egreso en `PLATFORM_ADMIN_ALLOWED_IPS` (espacios, no
comas). Las variables se pasan por `deploy/compose.stage.yml` y están documentadas en
`deploy/.env.example`, `deploy/stage-f1/env.stage-f1.example`, `deploy/README.md` y
`deploy/stage-f1/FORWARDED_HEADERS.md`. Una lista vacía deniega todo `/v1/admin*`; una entrada
inválida hace que Caddy rechace la configuración. Se validó localmente con
`caddy validate` (defaults y allowlist personalizada).

**Riesgo operativo aceptado:** con el default loopback el dashboard/admin remoto queda bloqueado
hasta configurar la IP del operador. Es intencional (fail-closed); la verificación con un borde
real y TLS sigue en el checklist de stage.

### H-06 — Validación IPv6 (Baja)

`validate_ipv6` rechaza ahora `::`, `:` simple en extremos, `:::`, más de un `::` y cuentas
incorrectas con `::`; acepta `1:2:3:4:5:6:7::` y las formas comprimidas válidas usadas por el
proyecto. Se mantiene el rechazo de la forma IPv4-mapeada. El self-test pasó de 28 a 31 fixtures y
se ejecuta en CI dentro del job `compose-config`.

**Decisión aceptada:** `::` es una IPv6 sintácticamente válida, pero no es una IP de proxy
utilizable; se rechaza explícitamente en la guarda y en el parseo del API.

### H-07 — Contrato OpenAPI (Baja)

Se documentaron:

- `429` en todos los endpoints protegidos (`RateLimited` con `Retry-After` y
  `X-Correlation-ID`);
- `500` no transitorio (`InternalServerError`, `internal_error`);
- el enum `ErrorCode` con los códigos estables de plataforma y las descripciones de `400`, `403`,
  `409` y `503` de cada grupo;
- `source` en `EntitlementDecision` y la razón `feature_app_mismatch`.

Redocly 1.34.4 (`--skip-rule=operation-4xx-response`) valida el documento con los dos warnings
cosméticos preexistentes (`info-license`, `no-server-example.com`).

**Aceptado/diferido:** los ejemplos del 400/429/500 son estáticos; no se validan contra la
implementación en CI. La coherencia se sostiene con los tests de integración y revisión.

### H-08 — Separar errores no transitorios de 503 (Baja)

Se agregó `DatabaseFailures` para clasificar excepciones:

- transitorias (`PlatformDatabaseUnavailableException`, SQLSTATE `08xxx`, `40001`, `40P01`,
  `53300`, `55P03`, `57P01`/`57P02`/`57P03`, `NpgsqlException` de conexión, timeout) ⇒
  `503 database_unavailable`;
- no transitorias (`PostgresException` con SQLSTATE distinto, incluido `42501`
  `insufficient_privilege`, y `42P01`/`42703`, etc.) ⇒ `500 internal_error`, con log de tipo y
  SQLSTATE pero sin detalle SQL al cliente.

`EntitlementEndpoints`, `CatalogEndpoints` y `AdminEndpointHelpers` usan el clasificador. Se
agregaron tests unitarios de `42501`, `42P01` y SQLSTATE transitorios.

### H-09 — `RateLimiting:Enabled` y 401 por IP (Baja)

`AddPlatformRateLimiting` respeta `RateLimiting:Enabled=false` devolviendo particiones
`GetNoLimiter` en las políticas admin/evaluate y en el limitador global. Se agregó
`UnauthenticatedPermitLimit` / `UnauthenticatedWindowSeconds` (defaults 60/60). `Program.cs` ejecuta
`UseRateLimiter()` después de `UseAuthentication()` y antes de `UseAuthorization()`; el limitador
global particiona las requests anónimas (que terminarían en 401) por `RemoteIpAddress` y excluye
sólo los endpoints `AllowAnonymous` (health/version). Se agregaron tests de integración para el
burst con 401 y para `Enabled=false`.

**Riesgo aceptado:** el tráfico autenticado a catálogos y otros endpoints sin política de grupo
sigue sin partición específica; el límite global sólo cubre el camino anónimo/401. Es el
comportamiento previo para tráfico autenticado y se mantiene fuera de esta remediación.

## Estado de las discrepancias

Las tres discrepancias abiertas por la auditoría no son hallazgos de seguridad nuevos: se
documentan con su estado, decisión y motivo. Dos se aceptan con defensa en profundidad y una se
resuelve con evidencia de test.

| Discrepancia | Estado | Decisión y motivo |
|---|---|---|
| **Idempotencia expirada** | **Resuelto** (test + documentación) | El TTL de idempotencia es 24 h. Una clave vencida **no** rehidrata la respuesta original: la fila se trata como ausente, se borra y la mutación se ejecuta de nuevo. `IdempotencyRetentionJob` purga filas después del TTL + gracia; la limpieza perezosa al reutilizar la clave sigue existiendo. F0.3 ya citaba el test `Expired_idempotency_key_does_not_rehydrate_the_old_response`; PR #14 lo materializa en `AdminIntegrationTests` (nuevo tenant, sin `Idempotency-Replayed`, auditoría del nuevo cambio). El reintento después del TTL es una mutación nueva por diseño, no un replay. |
| **`platform.tenants` sin RLS** | **Aceptado** (documentado) | `platform.tenants` es registro global y `platform_app` conserva `SELECT` sobre ella porque la evaluación necesita `status`/`plan_code`. No se agrega RLS: el tenant de la identidad sale del service token verificado, no del cuerpo/query, y la API no expone un listado de tenants a los apps. Riesgo residual: una credencial `platform_app` comprometida puede leer el registro global; se compensa con el secreto del rol, el borde de API y el aislamiento de red. Detalle en `docs/DB_ROLES.md` §4.1. |
| **GUC como defensa en profundidad** | **Aceptado** (documentado) | `app.tenant_id` se fija con `set_config(..., true)` dentro de la transacción y las consultas también filtran por `tenant_id`; RLS + GUC es defensa en profundidad, no autenticación. Un `platform_app` comprometido podría fijar la GUC para otro tenant y leer filas tenant-scoped; por eso el service token verificado y sus secretos son la frontera principal. No se pretende que RLS sea la única barrera ni se cambia el modelo en PR #14. |

### Implicación operativa

- No hay acción de código pendiente para `platform.tenants` ni para el GUC dentro del alcance de
  F1; si cambia el modelo de amenaza (por ejemplo, exponer `platform_app` a un proceso menos
  confiable), se requiere un ADR y una migración de RLS, no un parche de documentación.
- La idempotencia expirada queda cubierta por test de integración y por la documentación de
  `docs/DB_ROLES.md`; los errores de validación/negocio no se almacenan.
- La verificación de borde de `/v1/admin*` se agrega en PR #14:
  `deploy/stage-f1/verify-admin-allowlist.sh` comprueba 403 desde una IP no permitida y acceso
  desde la IP autorizada, sin tokens ni secretos.
