# Base de datos — control plane F0.1

PostgreSQL 18 es la única base de datos de la plataforma. Este directorio contiene el bootstrap de
roles y las migraciones del control plane; no contiene tablas de negocio de Ávila, BP Laboral ni
Convenciones. El modelo exacto de roles está en [docs/DB_ROLES.md](../docs/DB_ROLES.md).

## Archivos

| Ruta | Uso |
|---|---|
| `roles.sql` | Crea `platform_app`, `platform_admin`, `platform_auditor` y `platform_audit_writer` como `NOLOGIN`; concede `platform_audit_writer` a `platform_admin` |
| `migrations/0001_control_plane.sql` | Registro de tenants/apps, planes, membresías, entitlements, flags, kill switches, log append-only y RLS |
| `migrations/0002_reference_catalogs.sql` | Países, estados, municipios y monedas |
| `migrations/0003_admin_roles_and_audit.sql` | `actor_subject`, índices, RLS administrativa, grants de escritura y auditoría |
| `migrations/0004_reference_catalog_seed.sql` | Seed inicial idempotente de catálogos |
| `migrations/0005_admin_idempotency.sql` | Tabla operativa de idempotencia para mutaciones `/v1/admin` y grants de `platform_admin` |
| `migrations/0006_audit_cursor_index.sql` | Índice compuesto para la paginación keyset de auditoría |
| `migrations/0007_identity_oidc.sql` | Identidad ASP.NET Core Identity + OpenIddict, grants de `platform_admin` y roles iniciales |
| `dev/0001_smoke_data.sql` | Datos sintéticos para probar evaluación/admin; **nunca** aplicar en producción |

## Aplicar

El runner es de un solo uso; la API no migra al arrancar. Requiere `psql` y un usuario con permiso
para crear roles y objetos:

```bash
export PGHOST=127.0.0.1 PGPORT=5432 PGDATABASE=nexolaboral_platform
export PGUSER=platform_migrator PGPASSWORD=...
./scripts/migrate.sh
```

Con el compose de stage:

```bash
docker compose -f deploy/compose.stage.yml up -d platform-postgres
docker compose -f deploy/compose.stage.yml --profile tools run --rm platform-migrator
```

El runner registra cada archivo en `public.schema_migrations`. No aplica `dev/` automáticamente.
El seed de catálogos es una curaduría inicial: 4 países, 4 monedas, 24 entidades de primer nivel de
Venezuela y 36 municipios de Distrito Capital, Miranda y Carabobo. No es un censo completo.

## Roles y privilegios

| Rol | Runtime | Privilegios resumidos |
|---|---|---|
| `platform_migrator` | No | Dueño/DDL y migraciones; bootstrap del compose |
| `platform_app` | Sí | `SELECT` en control plane y catálogos; RLS por `app.tenant_id`; sin escritura |
| `platform_admin` | Sí | DML de configuración + lectura cross-tenant; `INSERT` de auditoría vía `platform_audit_writer`; DML de `idempotency_keys`; DML de usuarios/tablas `identity_*`; `SELECT` de `memberships` para claims; sin UPDATE/DELETE de auditoría |
| `platform_audit_writer` | No | Grant group de sólo `INSERT` en `platform.entitlement_changes` |
| `platform_auditor` | Sí | `SELECT` de auditoría, `tenants` y `apps` |

- `platform_app` no es dueño de las tablas, no tiene `BYPASSRLS` y no puede escribir. No se amplió
  a DML: la administración usa un data source separado (`ConnectionStrings:PlatformAdmin`).
- Las tablas tenant-scoped (`tenant_apps`, `memberships`, `tenant_entitlements`,
  `tenant_feature_flags`) tienen RLS `ENABLE` + `FORCE`. La política permite `current_user =
  'platform_admin'` o el `app.tenant_id` local.
- El API fija `app.tenant_id` con `set_config(..., true)` dentro de su transacción. Sin contexto,
  `platform_app` ve cero filas.
- `platform.entitlement_changes` es append-only: un trigger rechaza `UPDATE`, `DELETE` y
  `TRUNCATE`, y no existen grants de modificación.
- `platform.idempotency_keys` es una tabla operativa **no append-only**: `platform_admin` puede
  leer, insertar, actualizar y borrar sus registros (TTL 24 h). No es una fuente de auditoría. La
  clave se scopea a `(operation, actor_subject, idempotency_key)` y guarda el hash del request y la
  respuesta original para replay/409.
- No hay claves foráneas entre esta base y las bases de las apps. Los documentos de negocio no se
  guardan aquí; el patrón es por app (ADR-004).
- Los catálogos de país/estado/municipio/moneda son datos globales de referencia y no tienen
  `tenant_id`.

## Prueba manual de RLS

Con `platform_app` (no superusuario):

```sql
-- Sin contexto: 0 filas
SELECT count(*) FROM platform.tenant_entitlements;

-- Con contexto: sólo las filas del tenant
SELECT set_config('app.tenant_id', '11111111-1111-1111-1111-111111111111', false);
SELECT tenant_id, count(*) FROM platform.tenant_entitlements GROUP BY tenant_id;
```

Con `platform_admin` la RLS permite todo el control plane por `current_user = 'platform_admin'`.
Las pruebas de integración (`scripts/test-integration.sh`) verifican además que `platform_app` no
puede insertar y que `platform_admin` no puede actualizar auditoría.
