# Base de datos — control plane F0

PostgreSQL 18 es la única base de datos de la plataforma. Este directorio contiene el bootstrap de
rol y las migraciones del control plane; no contiene tablas de negocio de Ávila, BP Laboral ni
Convenciones.

## Archivos

| Ruta | Uso |
|---|---|
| `roles.sql` | Crea `platform_app` como rol sin login ni privilegios elevados. El deployment le da `LOGIN` y un secreto; nunca se guarda una contraseña aquí |
| `migrations/0001_control_plane.sql` | Registro de tenants/apps, planes, membresías, entitlements, flags, kill switches, log append-only y RLS |
| `migrations/0002_reference_catalogs.sql` | Países, estados, municipios y monedas |
| `dev/0001_smoke_data.sql` | Datos sintéticos para probar la API. **Nunca** aplicar en producción |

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

## Modelo y seguridad

- `platform_app` no es dueño de las tablas, no tiene `BYPASSRLS` y sólo recibe `SELECT` en F0. No
  puede escribir planes, entitlements, flags ni kill switches.
- Las tablas tenant-scoped `tenant_apps`, `memberships`, `tenant_entitlements` y
  `tenant_feature_flags` tienen RLS `ENABLE` + `FORCE`. El API fija `app.tenant_id` con
  `set_config(..., true)` dentro de su transacción; sin ese contexto, la lectura devuelve cero
  filas.
- Las tablas globales (`tenants`, `apps`, `plans`, `feature_definitions`, `plan_entitlements`,
  `global_kill_switches`) son del control plane. Las apps no reciben conexión a esta base.
- `platform.entitlement_changes` es append-only: un trigger rechaza `UPDATE`, `DELETE` y
  `TRUNCATE`.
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

La evidencia de F0 ejecutó esta prueba y confirmó 0 filas sin GUC y sólo el tenant elegido con
GUC, además de un `INSERT` denegado para `platform_app`.
