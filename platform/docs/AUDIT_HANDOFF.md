# Handoff para auditoría externa intensa

Estado: preparado en el PR #11 (`feat/f1-audit-binding-and-stage-preflight`). Este documento es
el punto de partida para una auditoría intensa del control plane con un revisor externo (Claude).
Lista los archivos críticos exactos, qué mirar en cada uno y qué garantías debe verificar. No
modifica CONSTITUTION.md ni los ADR-001..ADR-004: los auditor debe verificar que el código los
aplica.

## 0. Cómo usar este documento

1. Leer primero `CONSTITUTION.md`, `docs/ADR-001..004` y `docs/DB_ROLES.md`: son el contrato que
   el código debe cumplir (PostgreSQL único, sin Supabase, tenant resuelto por servidor,
   denegación por defecto, RLS en las apps).
2. Auditar por capas en el orden de abajo: base de datos → seguridad → endpoints → SDKs → borde.
3. Cada archivo lista los invariantes que el auditor debe intentar romper. Un hallazgo se
   registra con: archivo, línea, escenario de ataque y severidad propuesta.

## 1. Base de datos (migraciones y roles)

| Archivo | Qué auditar |
|---|---|
| `db/migrations/0001_control_plane.sql` | Esquema del control plane: `platform.apps`, `platform.tenants`, `tenant_apps` (unicidad `UNIQUE (app_id, external_tenant_ref)`), `feature_definitions`, `plan_entitlements`, `tenant_entitlements`, `feature_flags`, `entitlement_changes` (append-only), RLS en tablas tenant-scoped, grants por rol |
| `db/migrations/0002_reference_catalogs.sql` | Catálogos de referencia (countries/states/municipalities/currencies): sin datos de tenants, sin PII |
| `db/migrations/0003_admin_roles_and_audit.sql` | Roles `platform_admin`/`platform_auditor`: `platform_auditor` es SELECT-only sobre `entitlement_changes` (sin UPDATE/DELETE), `platform_admin` sin acceso de escritura a la tabla de auditoría |
| `db/migrations/0004_reference_catalog_seed.sql` | Seed de catálogos: idempotente, sin secretos |
| `db/migrations/0005_admin_idempotency.sql` | `platform.idempotency_keys`: unicidad y retención |
| `db/migrations/0006_audit_cursor_index.sql` | Índice compuesto `(occurred_at DESC, id DESC)` para paginación keyset |
| `db/roles.sql` | Bootstrap de roles: `platform_migrator` (bootstrap-only), `platform_app` (RLS, sin BYPASSRLS), `platform_admin`, `platform_auditor`; contraseñas por variable de entorno, nunca en el archivo |
| `deploy/postgres/init/01-platform-app.sh` | Creación de roles en el init del contenedor: sin contraseñas hardcodeadas |

Invariantes a verificar: denegación por defecto (un rol sin grant explícito no lee nada),
`platform_app` no puede leer filas de otro tenant (RLS), la auditoría es append-only, ningún rol
de runtime es superusuario ni dueño de las tablas.

## 2. Seguridad de la API (`src/platform-api/Security/`)

| Archivo | Qué auditar |
|---|---|
| `ServiceTokenValidator.cs` | Validación HMAC del service token `v1.*`: firma, expiración, clock skew, `app`/`tid` del payload; un token de otra app no evalúa capacidades ajenas |
| `ServiceTokenAuthenticationHandler.cs` | Autenticación: fail-closed ante token ausente/malformado; sin excepciones que filtren detalles |
| `ServiceTokenIssuer.cs` / `ServiceTokenOptions.cs` | Emisión y TTL (900 s) y skew (60 s); el secreto viene de configuración, nunca hardcodeado |
| `OperatorTokenIssuer.cs` / `OperatorTokenValidator.cs` | Tokens de operador: scopes (`platform.admin`, `platform.audit.read`), expiración, separación del secreto de service tokens |
| `PlatformAuthorization.cs` | Políticas: cada endpoint admin exige su scope; denegación por defecto |

Invariantes: el cuerpo de una request nunca define identidad (tenant/app vienen del token); un
token vencido o con firma inválida es 401, no 500; los secretos no aparecen en logs.

## 3. Endpoints y lógica de negocio (`src/platform-api/`)

| Archivo | Qué auditar |
|---|---|
| `Program.cs` | Registro de servicios, forwarded headers (sólo KnownProxies explícitos), rate limiting, sin endpoints de debug en producción |
| `Endpoints/EntitlementEndpoints.cs` | `POST /v1/entitlements/evaluate`: identidad del token, denegación por defecto, kill switch antes que plan/entitlement, 403 `tenant_app_not_mapped` |
| `Endpoints/AdminEndpoints.cs` | Alta de tenants/mapeos/entitlements/flags/kill switches con `Idempotency-Key`; sin DELETE de configuración tenant-scoped |
| `Endpoints/AdminAuditEndpoints.cs` | Binding manual de query: duplicados/malformados ⇒ 400 con `invalid_audit_filter`/`invalid_audit_window`/`invalid_audit_cursor`/`invalid_limit` (nunca 500); cursor `(occurred_at, id)` sin duplicados ni saltos |
| `Endpoints/AdminEndpointHelpers.cs` | Manejo de errores: excepciones de DB ⇒ 503 problem, sin stack traces al cliente |
| `Domain/EntitlementEvaluator.cs` | Orden de evaluación: kill switch → ventana de vigencia → plan → tenant flag; denegación por defecto en cada rama |
| `Infrastructure/PlatformAdminStore.cs` | SQL parametrizado (sin concatenación), transacciones, idempotencia |
| `Infrastructure/PlatformAuditReader.cs` | Conexión `platform_auditor` (SELECT-only), paginación keyset `(occurred_at, id)` |
| `Infrastructure/PlatformAuditWriter.cs` | Escritura append-only de la auditoría; sin PII en `before_state`/`after_state` |
| `Infrastructure/PostgresEntitlementStore.cs` | Lecturas con rol `platform_app` bajo RLS |
| `Infrastructure/PlatformRateLimiting.cs` | Particiones por IP real (con KnownProxies) y por tenant; 429 con `Retry-After` |
| `Infrastructure/AdminIdempotency.cs` | Replay de idempotency keys: misma respuesta, sin doble efecto |

## 4. SDKs de referencia

| Archivo | Qué auditar |
|---|---|
| `sdk/typescript/entitlements-client.ts` | Caché TTL ≤ 60 s, fail-closed (red/5xx/malformado ⇒ `denied`), kill switch sin cachear, 429 sin reintento, `X-Correlation-ID` |
| `sdk/typescript/entitlements-client.test.ts` | Cobertura de las reglas anteriores |
| `sdk/dotnet/NexoLaboral.Entitlements.Client/EntitlementsClient.cs` | Mismas reglas en .NET; token resuelto por llamada (rotación); sin fugas del token en excepciones |
| `sdk/dotnet/NexoLaboral.Entitlements.Client.Tests/EntitlementsClientTests.cs` | Cobertura equivalente |

Invariantes: ningún SDK cachea un kill switch activo; ningún SDK reintenta 429; un error nunca
se traduce en `allowed: true`.

## 5. Despliegue (compose, Caddy, guardas)

| Archivo | Qué auditar |
|---|---|
| `deploy/compose.stage.yml` | Sólo Caddy publica puertos (80/443); API `expose` interno; secretos por env file ignorado por Git; `PLATFORM_TEST_MIGRATOR_CONNECTION` ausente |
| `deploy/Caddyfile.stage` | TLS automático, sin puertos de admin expuestos, headers `X-Forwarded-*` construidos por Caddy (no pasados del cliente) |
| `deploy/stage-f1/validate-env.sh` | Guarda fail-closed: rechaza `REPLACE_WITH_*`, `172.0.0.1`, rangos, wildcards, IPs malformadas (IPv4 e IPv6 estructural); secretos ≥ 32 bytes |
| `deploy/stage-f1/env.stage-f1.example` | Sin valores reales; placeholders a propósito inválidos |
| `deploy/.env.example` | Ídem |
| `deploy/README.md` | Procedimiento de despliegue y validación del pase de IP real |

## 6. Contrato API

| Archivo | Qué auditar |
|---|---|
| `docs/openapi/platform-api.v1.yaml` | Coherencia con los endpoints reales: `/v1/entitlements/evaluate`, `/v1/admin/*`, códigos de error (`invalid_audit_filter`, `invalid_audit_window`, `invalid_audit_cursor`, `invalid_limit`, `tenant_app_not_mapped`), headers `X-Correlation-ID` e `Idempotency-Key` |
| `docs/openapi/platform-api.v1.yaml` (seguridad) | Esquema Bearer documentado; sin credenciales en la spec |

## 7. Documentos de contrato (contexto del auditor)

- `CONSTITUTION.md` — principios rectores (PostgreSQL único, denegación por defecto).
- `docs/ADR-001-identity-and-sessions.md` — identidad, service tokens como puente, OIDC objetivo.
- `docs/ADR-002-tenancy-and-rls.md` — tenancy, RLS, mapeo 1:1 Convenciones.
- `docs/ADR-003-entitlements-flags-kill-switches.md` — orden de evaluación y kill switches.
- `docs/ADR-004-document-storage-and-reference-catalogs.md` — catálogos y adjuntos.
- `docs/DB_ROLES.md` — roles de PostgreSQL y su alcance.
- `docs/SDK_INTEGRATION_CONTRACT.md` — contrato de evaluación para las apps.
- `docs/F1_STAGE_ADMISSION_CHECKLIST.md` — orden de admisión y precondiciones.
- `docs/F1_CONVENCIONES_INTEGRATION_PLAN.md` — contrato para el PR en `convencion-aspire-ai`.
- `docs/OIDC_SESSION_CONTRACT.md` — objetivo de sesiones OIDC.

## 8. Fuera del alcance de la auditoría

- Los repos de aplicación `avila-erp`, `bp-laboral` y `convencion-aspire-ai` (se auditan en sus
  propios repositorios; este handoff cubre sólo la plataforma).
- `src/dashboard/` (UI administrativa; puede auditarse en una pasada posterior).
- Los scripts de desarrollo bajo `scripts/dev/` (tokens de prueba, no usan secretos reales).
