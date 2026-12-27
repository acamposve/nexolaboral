# ADR-004 — Almacenamiento documental y catálogos de referencia en PostgreSQL

- **Estado:** Aceptado (mergeado en el PR #2); seed/API inicial de catálogos F0.1 en el PR #3.
- **Fecha:** 2026-12-27
- **Decisores:** Alex Campos Velazquez (`@acamposve`)
- **Contexto relacionado:** CONSTITUTION.md §7; ADR-001; ADR-002; AUDIT_STAGE.md.

## Contexto

Convenciones guarda documentos en Supabase Storage; BP Laboral usa un filesystem local; Ávila
todavía no eligió su almacenamiento (`DEC-004`). Los catálogos de país, estado, municipio y moneda
están implementados sólo en Convenciones; BP tiene tablas legacy y Ávila los tiene en diseño.

La decisión de plataforma es que PostgreSQL sea la única base de datos y la plataforma objetivo
de persistencia, identidad y almacenamiento. No se introduce S3, MinIO ni Supabase Storage como
dependencia nueva.

## Decisión

### 1. Catálogos de referencia

Los catálogos transversales son propiedad de la plataforma y viven en el esquema `platform`:

```text
platform.countries        (id, code ISO-3166-1 alpha-2, name, is_active)
platform.states           (id, country_id, code, name, is_active)
platform.municipalities   (id, state_id, name, is_active)
platform.currencies       (code ISO-4217 alpha-3, numeric_code, name, minor_units, is_active)
```

Reglas:

- Son datos **globales de referencia**, no tablas de negocio ni datos de un tenant. No llevan
  `tenant_id`, no se comparten entre apps por FK y las apps no escriben en ellas.
- Se aplican a la jerarquía país → estado → municipio con FKs `ON DELETE RESTRICT`, unicidad por
  nombre normalizado dentro del padre y claves compuestas que impiden asociar un municipio con el
  estado equivocado.
- Las apps reciben una copia cacheada de sólo lectura; la fuente de verdad sigue siendo la
  plataforma. No se aceptan escrituras de una app en el catálogo común.
- El catálogo no reemplaza los catálogos de dominio (sectores, tipos de empresa, taxonomías de
  comparación, competencias, etc.). Esos siguen siendo de cada aplicación.
- F0 crea el DDL, pero **no** carga datos ni expone un API de catálogos. La curaduría y la
  migración de datos existentes requieren una tarea y una validación posterior; el modelo de
  Convenciones (país/estado/municipio) es una fuente candidata, no una importación automática.
- Los tipos de cambio y su versionado no se incluyen en F0. Requieren un ADR posterior (fuente,
  vigencia, precisión y uso contable). `platform.currencies` sólo identifica la moneda.

### 2. Documentos: cada aplicación en su propia base PostgreSQL

Se rechaza un `platform.documents` central que mezcle archivos de las tres apps. La plataforma
tiene prohibido compartir tablas de negocio y no tendrá claves foráneas cruzadas. El almacenamiento
documental se implementa **dentro de la base de cada aplicación**, con un patrón común.

Patrón de referencia (aplicable en la base de la app, no en la base de plataforma):

```sql
-- tenant_id usa el tipo local de la app: uuid en Ávila/Convenciones, bigint en BP Laboral.
CREATE TABLE app.documents (
    id               uuid        PRIMARY KEY,
    tenant_id        uuid        NOT NULL,
    original_name    text        NOT NULL,
    content_type     text        NOT NULL,
    size_bytes       bigint      NOT NULL CHECK (size_bytes BETWEEN 1 AND 20971520),
    sha256           char(64)    NOT NULL,
    uploaded_by      uuid        NOT NULL,
    uploaded_at      timestamptz NOT NULL DEFAULT now(),
    deleted_at       timestamptz
);

CREATE TABLE app.document_blobs (
    document_id  uuid        PRIMARY KEY REFERENCES app.documents (id) ON DELETE CASCADE,
    content      bytea       NOT NULL,
    CONSTRAINT document_blob_size CHECK (octet_length(content) <= 20971520)
);
```

Reglas del patrón:

- **Sin tabla común ni bucket compartido.** Cada app decide el tipo de `tenant_id` y su política
  RLS; el patrón se adapta a su modelo. No hay una tabla `platform.documents` para contenido de
  negocio.
- **RLS obligatoria** en ambas tablas (ENABLE + FORCE) o un control compensatorio aprobado. El rol
  de aplicación no es dueño del esquema ni tiene `BYPASSRLS`.
- **Contenido en PostgreSQL** como `bytea` en F0, con un máximo de 20 MiB por objeto. Es atómico
  con la metadata, se incluye en el backup de la base y evita una segunda tecnología de
  persistencia. Los archivos mayores requieren un ADR posterior (p. ej. PostgreSQL Large Objects o
  un almacén de objetos aprobado).
- **Sin URLs públicas.** La descarga pasa por el API de la app, con autenticación, autorización
  por tenant/recurso y verificación de pertenencia. No se sirve el contenido desde el web root.
- **Integridad:** se guarda SHA-256, tamaño y content-type; el tipo se valida contra una allowlist
  y no se confía en el nombre/extensión del cliente.
- **Ciclo de vida:** borrado lógico posterior o físico según la política de la app, con retención
  y auditoría. El borrado del documento debe eliminar el blob en la misma transacción.
- **Búsqueda y antivirus** no se resuelven en F0; si se requieren, se diseñan por app o como
  servicio común con un ADR posterior, sin copiar el archivo fuera de su base.
- **Backup/restauración**: el contenido crece con la base. La capacidad, el tiempo de restauración
  y el size del volumen se monitorean por app. El respaldo de la base incluye los blobs.

### 3. Relación con Supabase

- No se crea una dependencia activa nueva de Supabase Auth, Database ni Storage.
- Convenciones conserva su código actual hasta su migración; la plataforma no le añade nuevas
  integraciones con Supabase. La migración de sus documentos deberá exportar desde Supabase
  Storage, importar al patrón de su base y verificar SHA-256; no se ha ejecutado en F0.
- La base de plataforma no contiene datos de clientes ni archivos de las apps.

### 4. Relación con identidad

Los usuarios y credenciales pertenecen al control plane de identidad de ADR-001 y viven en
PostgreSQL. Los documentos y catálogos de este ADR no duplican usuarios ni credenciales. La
referencia `uploaded_by` de cada app apunta a su identidad local; el vínculo con la identidad de
plataforma se resuelve por `platform.account_links` cuando se implemente.

## Consecuencias

- Una sola tecnología de persistencia para datos, identidad y documentos: PostgreSQL.
- El tamaño de las bases y los backups crece con los documentos; la capacidad y el RTO deben
  medirse antes de producción.
- El límite de 20 MiB y el uso de `bytea` simplifican F0 pero no sirven para archivos grandes sin
  un nuevo ADR.
- Los catálogos de referencia requieren curaduría y un API de lectura; copias locales pueden
  quedar desactualizadas y necesitan sincronización.
- La migración de documentos y catálogos existentes es trabajo posterior, no una consecuencia
  automática de este ADR.
- No hay una dependencia nueva de Supabase; las integraciones existentes que aún usan Supabase
  deben retirarse antes de producción.

## Implementación F0 / F0.1

- Migración `0002_reference_catalogs.sql`: `countries`, `states`, `municipalities`, `currencies`,
  con restricciones e índices; `platform_app` sólo tiene `SELECT`.
- F0.1 agrega la migración idempotente `0004_reference_catalog_seed.sql` con una curaduría inicial
  (4 países, 4 monedas, 24 entidades de primer nivel de Venezuela y 36 municipios de tres estados)
  y endpoints de lectura `/v1/catalogs/...` con test de integración. No hay API de escritura de
  catálogos ni censo completo.
- No se implementa `app.documents`/`document_blobs` en ninguna app. El patrón anterior es la guía
  para la implementación por aplicación; el reporte de riesgos de F0.1 lo marca como no ejecutado.
- No hay Supabase en dependencias, configuración ni compose de este repo.

## Seguimiento

1. Curaduría y seed de catálogos (empezando por Venezuela y las monedas usadas).
2. API read-only de catálogos y sincronización/caché en apps.
3. Migración de documentos de Convenciones desde Supabase Storage y verificación de checksums.
4. Implementación del patrón documental en Ávila y BP según sus decisiones de producto.
5. ADR de tipos de cambio y de archivos mayores a 20 MiB si se necesitan.
6. Evaluación de antivirus, cifrado de campo y retención/legal hold por tipo de documento.
