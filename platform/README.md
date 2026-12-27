# NexoLaboral Platform

Base común y orquestador de tres productos que hoy viven en repositorios separados:

| Aplicación | Repositorio | Rol en la plataforma |
|---|---|---|
| **Ávila ERP** | `acamposve/avila-erp` | ERP multiempresa (ventas, compras, inventario, facturación, contabilidad) |
| **BP Laboral** | `acamposve/bp-laboral` | Personas, cargos, compensación, beneficios y desempeño |
| **Convenciones** | `acamposve/convencion-aspire-ai` | Inteligencia documental sobre convenciones colectivas |

> **Estado de esta fundación (2026-12-27):** repositorio creado, rama `main` protegida y PR #1
> abierto con la constitución y la auditoría. Este PR contiene **sólo documentación**; no hay
> código de plataforma ni autorización de despliegue, ni de procesamiento de datos reales.

## Qué contiene este repositorio

| Documento | Propósito |
|---|---|
| [CONSTITUTION.md](CONSTITUTION.md) | Reglas de arquitectura, tenancy, seguridad, flags/entitlements y PRs del espacio común |
| [docs/AUDIT_STAGE.md](docs/AUDIT_STAGE.md) | Madurez de cada app para un entorno `stage` (LISTA / CONDICIONAL / BLOQUEADA) |
| [docs/COMMON_EXTRACTION_MATRIX.md](docs/COMMON_EXTRACTION_MATRIX.md) | Inventario de módulos y entidades comunes, divergencias de esquema y riesgos de acoplamiento |
| [docs/SINGLE_DROPLET_PLAN.md](docs/SINGLE_DROPLET_PLAN.md) | Propuesta de unificación en un solo droplet: Docker Compose, reverse proxy, toggles y aislamiento |

## Veredicto de stage

| Aplicación | Veredicto | Motivo | Condición para el stage unificado |
|---|---|---|---|
| Convenciones | **LISTA** | Stage HTTPS operativo, CI verde, migraciones, RLS y compose propio | Dimensión multi-tenant, alcance de `company.read_all`, redeploy sobre `main` |
| BP Laboral | **CONDICIONAL** | Droplet de prueba desplegado por workflow manual; tests e CI verdes | RLS/defensa en base, containerización, flags/entitlements por tenant |
| Ávila ERP | **BLOQUEADA** | No existe artefacto desplegable ni frontend; el worker no existe | Frontend, worker, container, cableado de flags y despliegue de stage |

El detalle de cada hallazgo y su evidencia están en [docs/AUDIT_STAGE.md](docs/AUDIT_STAGE.md).

## Gobierno del repositorio

- `main` está protegida con un ruleset activo: Pull Request obligatorio, una aprobación
  requerida, sin auto-merge y sin pushes directos, force-push ni borrado de la rama.
- El único bypass es el usuario `acamposve`, limitado a la regla de Pull Request. El propietario
  sigue siendo el único que revisa y hace merge; ningún agente ni automatización hace merge.
- Cada cambio entra por una rama y un PR. El PR #1 está abierto y **no se ha mergeado**.

## Siguiente paso

Revisión manual del PR #1 por `@acamposve`. Después del merge, el trabajo se ordena según las
decisiones abiertas de la auditoría y de la constitución (modelo de tenant de Convenciones, RLS de
BP Laboral, identidad común, catálogos de referencia y bloqueos de Ávila ERP).
