# NexoLaboral Platform

Base común y orquestador de tres productos que hoy viven en repositorios separados:

| Aplicación | Repositorio | Rol en la plataforma |
|---|---|---|
| **Ávila ERP** | `acamposve/avila-erp` | ERP multiempresa (ventas, compras, inventario, facturación, contabilidad) |
| **BP Laboral** | `acamposve/bp-laboral` | Personas, cargos, compensación, beneficios y desempeño |
| **Convenciones** | `acamposve/convencion-aspire-ai` | Inteligencia documental sobre convenciones colectivas |

> **Estado (2026-12-27):** PR #1, #2 y #3 mergeados. El PR #4 abre F0.2: endurecimiento de
> `/v1/admin` con idempotencia y correlación estricta, edición administrativa y auditoría filtrable
> en el dashboard, y contrato técnico de OIDC/sesión. No hay despliegue a producción ni
> autorización de datos reales.

PostgreSQL es la única base de datos y la plataforma objetivo de persistencia, identidad y
almacenamiento. No se introduce una dependencia activa de Supabase en este repositorio.

## Documentos de gobierno, arquitectura y evidencia

| Documento | Propósito |
|---|---|
| [CONSTITUTION.md](CONSTITUTION.md) | Reglas de arquitectura, tenancy, seguridad, flags/entitlements y PRs |
| [docs/AUDIT_STAGE.md](docs/AUDIT_STAGE.md) | Madurez de cada app para stage (LISTA / CONDICIONAL / BLOQUEADA) |
| [docs/COMMON_EXTRACTION_MATRIX.md](docs/COMMON_EXTRACTION_MATRIX.md) | Inventario común, divergencias de esquema y riesgos de acoplamiento |
| [docs/SINGLE_DROPLET_PLAN.md](docs/SINGLE_DROPLET_PLAN.md) | Propuesta de unificación en un solo droplet |
| [docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md](docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md) | Roadmap de convergencia: SDK versionado → monorepo → un solo stack en el droplet |
| [docs/F1_STAGE_SMOKE_RUNBOOK.md](docs/F1_STAGE_SMOKE_RUNBOOK.md) | Runbook de smoke F1 en stage: borde, correlación, kill switch y guards |
| [docs/adr/](docs/adr/README.md) | ADR-001 identidad, ADR-002 tenancy/RLS, ADR-003 entitlements, ADR-004 almacenamiento/catálogos |
| [docs/DB_ROLES.md](docs/DB_ROLES.md) | Roles PostgreSQL exactos: lectura, administración, append, auditoría e idempotencia |
| [docs/OIDC_SESSION_CONTRACT.md](docs/OIDC_SESSION_CONTRACT.md) | Contrato propuesto de OIDC/BFF, sesión y reemplazo gradual de HMAC |
| [docs/OIDC_PROVIDER.md](docs/OIDC_PROVIDER.md) | Primer corte implementado del proveedor OIDC: endpoints, claims, claves y límites |
| [docs/openapi/platform-api.v1.yaml](docs/openapi/platform-api.v1.yaml) | Contrato HTTP/OpenAPI del control plane |
| [docs/F0_13_RISKS_AND_LIMITATIONS.md](docs/F0_13_RISKS_AND_LIMITATIONS.md) | Riesgos, matriz local y pendientes de F0.13 (cierre F1) |
| [docs/F0_2_RISKS_AND_LIMITATIONS.md](docs/F0_2_RISKS_AND_LIMITATIONS.md) | Riesgos, límites y verificación de F0.2 |
| [docs/F0_1_RISKS_AND_LIMITATIONS.md](docs/F0_1_RISKS_AND_LIMITATIONS.md) | Evidencia histórica de F0.1 |
| [docs/F0_RISKS_AND_LIMITATIONS.md](docs/F0_RISKS_AND_LIMITATIONS.md) | Evidencia histórica de F0 |

## Estructura del repositorio

```text
src/platform-api/     API F0.2 (.NET 10): evaluación, catálogos, administración, auditoría e idempotencia
src/dashboard/        Dashboard React + Vite (mapeos, toggles y auditoría; sólo consume el API)
db/                   roles.sql, migraciones 0001-0007 y seed sintético de dev
deploy/               compose.stage.yml, Caddyfile y bootstrap de PostgreSQL
scripts/              migrate.sh, test-integration.sh y helpers de tokens de desarrollo
tests/                Unit tests e integration tests HTTP contra PostgreSQL real
docs/                 Constitución, auditoría, ADRs, roles, contrato y riesgos
```

## Inicio rápido local

Requisitos: .NET SDK 10, Node 22, Docker/Compose y `psql` (el migrador lo usa dentro de
`postgres:18-alpine`).

```bash
dotnet restore NexoLaboral.slnx
dotnet test NexoLaboral.slnx -c Release --filter "Category!=Integration"
./scripts/test-integration.sh          # PostgreSQL 18 efímero con los tres roles de runtime

cp deploy/.env.example deploy/.env     # reemplazar contraseñas y secretos
docker compose -f deploy/compose.stage.yml up -d platform-postgres
docker compose -f deploy/compose.stage.yml --profile tools run --rm platform-migrator
docker compose -f deploy/compose.stage.yml up -d --build platform-api platform-dashboard platform-edge
```

El dashboard queda en `http://localhost/dashboard/`. Los catálogos ya traen un seed inicial; para
crear tenants/planes/features sintéticos se puede aplicar `db/dev/0001_smoke_data.sql`.

### Token de aplicación (evaluación)

```bash
export PLATFORM_SERVICE_TOKEN_SECRET=...   # el mismo AVILA_SERVICE_TOKEN_SECRET del stage
TOKEN=$(python3 scripts/dev/mint-service-token.py \
  --app avila --tenant 11111111-1111-1111-1111-111111111111)

curl -sS -X POST http://localhost/v1/entitlements/evaluate \
  -H "Authorization: Bearer $TOKEN" \
  -H 'Content-Type: application/json' \
  -d '{"capabilities":["avila.sales.invoice.issue"]}'

curl -sS http://localhost/v1/catalogs/countries -H "Authorization: Bearer $TOKEN"
```

### Token de operador (administración y dashboard)

```bash
export PLATFORM_OPERATOR_TOKEN_SECRET=...  # el mismo del stage
TOKEN=$(python3 scripts/dev/mint-operator-token.py \
  --subject acamposve --scope platform.admin --scope platform.audit.read)

curl -sS http://localhost/v1/admin/tenants -H "Authorization: Bearer $TOKEN"

# Las mutaciones exigen Idempotency-Key y un motivo para los toggles.
curl -sS -X PUT http://localhost/v1/admin/kill-switches/avila.mantenimiento \
  -H "Authorization: Bearer $TOKEN" \
  -H 'Idempotency-Key: 7f2c4c9e-2d5b-4ef7-9a3e-2b7c8d1e6f40' \
  -H 'X-Correlation-ID: manual-mantenimiento-001' \
  -H 'Content-Type: application/json' \
  -d '{"enabled":true,"reason":"Ventana de mantenimiento"}'
```

El dashboard pide ese operator token en pantalla y lo mantiene sólo en memoria. Para la vista de
auditoría el token además debe incluir `platform.audit.read`. Es un puente temporal F0.2; el
proveedor OIDC propio ya tiene un primer corte ([estado](docs/OIDC_PROVIDER.md)), mientras que el
BFF, la cookie de sesión y MFA siguen siendo objetivo
([contrato](docs/OIDC_SESSION_CONTRACT.md)). No se usa Supabase Auth.

> No aplicar `db/dev/` en producción. Los tokens `op1.*` y `v1.*` son bridges de stage y no
> identidad de usuario final.

## API F0.2

| Ruta | Auth | Uso |
|---|---|---|
| `GET /health`, `/health/live`, `/health/ready`, `/version` | Anónimo | Salud, readiness y versión |
| `POST /v1/entitlements/evaluate` | Service token (`v1.*`) | Evalúa entitlements con tenant resuelto por servidor |
| `GET /v1/catalogs/...` | Service token u operator token | Países, estados, municipios y monedas (sólo lectura) |
| `/v1/admin/tenants`, `/apps`, `/features`, `/entitlements`, `/flags`, `/kill-switches` | Operator token con `platform.admin` + `Idempotency-Key` en mutaciones | Administración con auditoría e idempotencia |
| `GET /v1/admin/changes` | Operator token con `platform.audit.read` | Auditoría por tenant/app/correlación y `occurredAfter`/`occurredBefore`; paginación determinista con cursor compuesto `occurredBefore`+`cursorId` |

Todas las mutaciones `/v1/admin` requieren `Idempotency-Key`; la misma clave con el mismo request
reproduce la respuesta original y con un request distinto devuelve `409`. `X-Correlation-ID` se
valida estrictamente: ausente se genera, presente e inválido devuelve `400`. La regla de
idempotencia, el TTL de 24 horas y los grants están en [docs/DB_ROLES.md](docs/DB_ROLES.md).

F0.3 añade hardening operativo:

- **Retención de idempotencia**: `IdempotencyRetentionJob` purga las claves expiradas (intervalo y
  gracia configurables en `IdempotencyRetention`); una clave expirada no rehidrata respuestas
  antiguas, la mutación se ejecuta de nuevo.
- **Rate limiting**: `/v1/admin` y `/v1/admin/changes` se limitan por actor+IP (default 60/min) y
  `/v1/entitlements/evaluate` por app+tenant+IP (default 300/min); configurable en `RateLimiting`.
  El 429 incluye `Retry-After`, `X-Correlation-ID` y cuerpo `problem+json`.
- **Contrato de integración**: las apps evalúan entitlements con el middleware de referencia
  [sdk/typescript/entitlements-client.ts](sdk/typescript/entitlements-client.ts) — caché TTL ≤ 60 s,
  fail-closed y kill switch sin cachear. Detalles en
  [docs/SDK_INTEGRATION_CONTRACT.md](docs/SDK_INTEGRATION_CONTRACT.md).

El contrato completo está en [docs/openapi/platform-api.v1.yaml](docs/openapi/platform-api.v1.yaml).
La cadena de evaluación es: kill switch → estado del tenant → entitlement del plan → concesión del
tenant → definición de feature → flag efectivo; ante duda, deniega. La auditoría se escribe en la
misma transacción que el cambio, con `actor_subject`, `before_state`, `after_state` y
`correlation_id`.

## Veredicto de stage

| Aplicación | Veredicto | Motivo | Condición para el stage unificado |
|---|---|---|---|
| Convenciones | **LISTA** | Stage HTTPS operativo, CI verde, migraciones, RLS y compose propio | Dimensión multi-tenant/company, alcance de `company.read_all`, Supabase, redeploy sobre `main` |
| BP Laboral | **CONDICIONAL** | Droplet de prueba desplegado; CI y tests reportados | RLS/defensa en base, containerización, flags/entitlements por tenant |
| Ávila ERP | **BLOQUEADA** | Sin artefacto desplegable ni frontend; el worker no existe | Frontend, worker, container, cableado de flags y despliegue de stage |

El detalle está en [docs/AUDIT_STAGE.md](docs/AUDIT_STAGE.md). F0.2 no modifica las apps.

## Gobierno del repositorio

- `main` está protegida con un ruleset activo: Pull Request obligatorio, una aprobación requerida,
  sin auto-merge y sin pushes directos, force-push ni borrado.
- El único bypass es el usuario `acamposve`, limitado a la regla de Pull Request. El propietario
  es el único que revisa y hace merge; ningún agente ni automatización hace merge.
- Cada cambio entra por una rama y un PR. El PR #5 (F0.3) está abierto y **no se ha mergeado**.

## Próximos pasos

1. Revisión y aprobación de F0.3: retención de idempotencia, rate limiting, dashboard CRUD y
   contrato de integración para las apps.
2. Implementar el contrato OIDC/BFF, MFA y sesiones revocables; retirar gradualmente los puentes
   HMAC.
3. Revocación de tokens, edición de vigencias y UI de entitlements de plan; calibrar los límites de
   rate limiting con métricas de stage.
4. Implementar RLS en BP Laboral y decidir multi-company en Convenciones.
5. Integrar las aplicaciones al control plane usando el contrato de integración y avanzar al stage
   unificado.
