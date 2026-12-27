# NexoLaboral Platform

Base común y orquestador de tres productos que hoy viven en repositorios separados:

| Aplicación | Repositorio | Rol en la plataforma |
|---|---|---|
| **Ávila ERP** | `acamposve/avila-erp` | ERP multiempresa (ventas, compras, inventario, facturación, contabilidad) |
| **BP Laboral** | `acamposve/bp-laboral` | Personas, cargos, compensación, beneficios y desempeño |
| **Convenciones** | `acamposve/convencion-aspire-ai` | Inteligencia documental sobre convenciones colectivas |

> **Estado (2026-12-27):** PR #1 mergeado (constitución y auditoría). El PR #2 abre la fundación
> F0: estructura del repositorio, ADRs, control plane mínimo sobre PostgreSQL, DDL, contrato HTTP
> y compose de stage. No hay despliegue a producción ni autorización de datos reales.

PostgreSQL es la única base de datos y la plataforma objetivo de persistencia, identidad y
almacenamiento. No se introduce una dependencia activa de Supabase en este repositorio.

## Documentos de gobierno y auditoría

| Documento | Propósito |
|---|---|
| [CONSTITUTION.md](CONSTITUTION.md) | Reglas de arquitectura, tenancy, seguridad, flags/entitlements y PRs |
| [docs/AUDIT_STAGE.md](docs/AUDIT_STAGE.md) | Madurez de cada app para stage (LISTA / CONDICIONAL / BLOQUEADA) |
| [docs/COMMON_EXTRACTION_MATRIX.md](docs/COMMON_EXTRACTION_MATRIX.md) | Inventario común, divergencias de esquema y riesgos de acoplamiento |
| [docs/SINGLE_DROPLET_PLAN.md](docs/SINGLE_DROPLET_PLAN.md) | Propuesta de unificación en un solo droplet |
| [docs/adr/](docs/adr/README.md) | ADR-001 identidad, ADR-002 tenancy/RLS, ADR-003 entitlements, ADR-004 almacenamiento y catálogos |
| [docs/openapi/platform-api.v1.yaml](docs/openapi/platform-api.v1.yaml) | Contrato HTTP/OpenAPI del control plane |
| [docs/F0_RISKS_AND_LIMITATIONS.md](docs/F0_RISKS_AND_LIMITATIONS.md) | Riesgos, límites y qué no se probó en F0 |

## Estructura del repositorio

```text
src/platform-api/     API mínima del control plane (.NET 10, PostgreSQL, RLS)
src/dashboard/        Placeholder documentado del shell/dashboard (sin UI en F0)
db/                   roles.sql, migraciones SQL y datos sintéticos de smoke
deploy/               compose.stage.yml, Caddyfile y bootstrap de PostgreSQL
scripts/              migrate.sh y mint-service-token.py (ayuda local de F0)
tests/                Pruebas unitarias del evaluador y de los service tokens
docs/                 Constitución, auditoría, ADRs, contrato y riesgos
```

## Inicio rápido local

Requisitos: .NET SDK 10, Docker/Compose y, para el migrador, `psql` en el contenedor
`postgres:18-alpine`.

```bash
dotnet restore NexoLaboral.slnx
dotnet test NexoLaboral.slnx -c Release

cp deploy/.env.example deploy/.env       # reemplazar contraseñas y secretos
docker compose -f deploy/compose.stage.yml up -d platform-postgres
docker compose -f deploy/compose.stage.yml --profile tools run --rm platform-migrator
docker compose -f deploy/compose.stage.yml up -d --build platform-api platform-edge
```

Con datos sintéticos y el token de servicio:

```bash
docker compose -f deploy/compose.stage.yml exec -T platform-postgres \
  psql -U platform_migrator -d nexolaboral_platform -v ON_ERROR_STOP=1 \
  < db/dev/0001_smoke_data.sql

export PLATFORM_SERVICE_TOKEN_SECRET=...   # el mismo AVILA_SERVICE_TOKEN_SECRET del stage
TOKEN=$(python3 scripts/dev/mint-service-token.py \
  --app avila --tenant 11111111-1111-1111-1111-111111111111)

curl -sS -X POST http://localhost/v1/entitlements/evaluate \
  -H "Authorization: Bearer $TOKEN" \
  -H 'Content-Type: application/json' \
  -d '{"capabilities":["avila.sales.invoice.issue"]}'
```

No aplicar `db/dev/` en producción. El puente de service token es temporal y no es identidad de
usuario final (ADR-001).

## API F0

| Ruta | Auth | Uso |
|---|---|---|
| `GET /health`, `GET /health/live` | Anónimo | Liveness del proceso |
| `GET /health/ready` | Anónimo | Base alcanzable y migración aplicada; `503` si no |
| `GET /version` | Anónimo | Servicio, versión, commit y entorno |
| `POST /v1/entitlements/evaluate` | Service token | Evalúa entitlements y flags con tenant resuelto por servidor |

La evaluación aplica kill switch → estado del tenant → entitlement del plan → concesión del
tenant → definición de feature → flag efectivo. Ante duda, deniega. La especificación completa
está en [docs/openapi/platform-api.v1.yaml](docs/openapi/platform-api.v1.yaml).

## Veredicto de stage

| Aplicación | Veredicto | Motivo | Condición para el stage unificado |
|---|---|---|---|
| Convenciones | **LISTA** | Stage HTTPS operativo, CI verde, migraciones, RLS y compose propio | Dimensión multi-tenant/company, alcance de `company.read_all`, Supabase, redeploy sobre `main` |
| BP Laboral | **CONDICIONAL** | Droplet de prueba desplegado; CI y tests reportados | RLS/defensa en base, containerización, flags/entitlements por tenant |
| Ávila ERP | **BLOQUEADA** | Sin artefacto desplegable ni frontend; el worker no existe | Frontend, worker, container, cableado de flags y despliegue de stage |

El detalle está en [docs/AUDIT_STAGE.md](docs/AUDIT_STAGE.md).

## Gobierno del repositorio

- `main` está protegida con un ruleset activo: Pull Request obligatorio, una aprobación requerida,
  sin auto-merge y sin pushes directos, force-push ni borrado.
- El único bypass es el usuario `acamposve`, limitado a la regla de Pull Request. El propietario
  es el único que revisa y hace merge; ningún agente ni automatización hace merge.
- Cada cambio entra por una rama y un PR. El PR #2 está abierto y **no se ha mergeado**.

## Próximos pasos

1. Revisión y aprobación de los ADRs fundacionales.
2. Implementar el proveedor OIDC y retirar el puente HMAC (ADR-001).
3. Implementar RLS en BP Laboral y decidir `tenant_id`/multi-company en Convenciones (ADR-002).
4. API administrativa de entitlements/flags, gateway y enforcement en cada app (ADR-003).
5. Curaduría de catálogos, almacenamiento documental por app y migración de documentos (ADR-004).
