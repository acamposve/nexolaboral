# Roles de base de datos — modelo F0.1

**Fecha:** 2026-12-28
**Alcance:** base de plataforma `nexolaboral_platform` (PostgreSQL 18).  
**Decisión relacionada:** ADR-001, ADR-002, ADR-003.

---

## 1. Por qué hay más de un rol

F0 arrancó con un único rol de runtime, `platform_app`, que sólo tenía `SELECT`. Eso resolvía
lectura/evaluación, pero **no** alcanzaba para la administración F0.1: registrar tenants y mapeos,
escribir entitlements/flags/kill switches y appendear auditoría. La ambigüedad se resuelve
separando explícitamente:

- lectura/evaluación;
- escritura administrativa;
- append de auditoría;
- lectura de auditoría.

Ninguno de esos roles es dueño del esquema. El dueño/DDL es el rol de migración, que no usa la API
en runtime.

## 2. Tabla de roles

| Rol | Login | Uso | Privilegios | RLS |
|---|---|---|---|---|
| `platform_migrator` | Sí (bootstrap) | Aplicar `roles.sql` y migraciones; dueño del esquema | DDL / owner; sin uso por la API | No aplica (owner/superusuario en stage) |
| `platform_app` | Sí | Evaluación, catálogos, health de solo lectura | `SELECT` en tablas de control plane y catálogos. Sin escritura, sin auditoría | Sí: `app.tenant_id` |
| `platform_admin` | Sí | Endpoints `/v1/admin/*`; writer de auditoría e idempotencia en la misma transacción; runtime de ASP.NET Core Identity/OpenIddict; provisión y baja de usuarios | `SELECT/INSERT/UPDATE` en tenants, `tenant_apps`, planes, feature definitions, tenant entitlements, tenant feature flags y kill switches; `SELECT/INSERT/DELETE` en `plan_entitlements`; `SELECT` en apps; `SELECT/INSERT/UPDATE/DELETE` en `idempotency_keys`; DML en `platform.users` y en las tablas `identity_*`; `SELECT` en `platform.memberships` para el claim `tenant_id`, más `INSERT`/`DELETE` para la provisión y la baja compensatoria. `INSERT` en auditoría vía `platform_audit_writer` | Sí: `current_user = 'platform_admin'` permite todas las filas |
| `platform_audit_writer` | No (grant group) | Agrupar el privilegio de append de auditoría; heredado por `platform_admin` | Sólo `INSERT` en `platform.entitlement_changes`. Sin `UPDATE`/`DELETE`/`TRUNCATE` | La tabla de auditoría no tiene RLS |
| `platform_auditor` | Sí | Endpoint de lectura de cambios (`GET /v1/admin/changes`) | `SELECT` en `platform.entitlement_changes`, `platform.tenants` y `platform.apps` | No aplica a la tabla de auditoría; sin acceso a tablas tenant |

### 2.1 Por qué `platform_audit_writer` es un rol separado

`platform_admin` necesita escribir el cambio **y** su fila de auditoría en la misma transacción.
Para no dar `UPDATE`/`DELETE` sobre auditoría al rol que administra, el permiso de append se
concede a un grant group sin login (`platform_audit_writer`) y se hereda por `platform_admin`.
El resultado efectivo es: `platform_admin` puede `INSERT` auditoría, pero no modificarla ni
borrarla. La tabla además tiene un trigger append-only y no tiene grants de `UPDATE`/`DELETE`.

### 2.2 Por qué `platform_app` no se amplió a escritura

Podría haberse dado DML a `platform_app`, pero eso violaría el principio de mínimo privilegio y
haría que un error en el evaluador o en un catálogo tuviera capacidad de escribir el control
plane. `platform_app` sigue siendo estrictamente de lectura. Las escrituras usan un data source
distinto (`ConnectionStrings:PlatformAdmin`) y la lectura de auditoría otro
(`ConnectionStrings:PlatformAudit`).

## 3. Conexiones de la API

| Configuración | Rol | Uso |
|---|---|---|
| `ConnectionStrings:Platform` | `platform_app` | Evaluator, catálogos, readiness |
| `ConnectionStrings:PlatformAdmin` | `platform_admin` | Administración, vistas cross-tenant, writer de auditoría, Identity/OpenIddict |
| `ConnectionStrings:PlatformAudit` | `platform_auditor` | `GET /v1/admin/changes` |

En `Staging`/`Production` la API exige las tres conexiones al arrancar. En `Development` puede
arrancar sin ellas para salud/versión, pero los endpoints de datos fallan cerrados con `503`.

El composing de stage crea los tres roles con `LOGIN` y contraseña en el primer arranque de
PostgreSQL. `db/roles.sql` crea los roles como `NOLOGIN` cuando se ejecuta en un entorno de CI o
en un volumen existente; el operador debe otorgar `LOGIN`/contraseña en ese caso.

## 4. RLS y defensa en profundidad del tenant

Las cuatro tablas tenant-scoped del control plane usan la política:

```sql
USING (
    current_user = 'platform_admin'
    OR tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid
)
WITH CHECK ( ... la misma condición ... )
```

Consecuencias:

- `platform_app` debe fijar `app.tenant_id` localmente en la transacción; sin el GUC, la lectura
  devuelve cero filas.
- `platform_admin` ve todas las filas por ser el **current_user** del rol, sin necesidad de GUC. Un
  lector con `platform_app` no puede reclamar ese privilegio con un `set_config`, porque no es
  miembro de `platform_admin`.
- `platform_auditor` no lee tablas tenant-scoped; sólo el log de auditoría y las tablas de
  contexto `tenants`/`apps`.

### 4.1 `platform.tenants` y el GUC como defensa en profundidad

`platform.tenants` es una tabla de registro **global** y no tiene RLS por diseño: el evaluador
necesita leer `status` y `plan_code` del tenant del token. `platform_app` conserva `SELECT` sobre
ella (igual que sobre `apps`, `plans`, `feature_definitions`, `plan_entitlements` y
`global_kill_switches`), y eso **no** convierte al tenant del cuerpo de la request en identidad.

La frontera principal es el service token verificado: `ServiceTokenValidator` deriva `app` y `tid`
de la firma y `EntitlementEndpoints` nunca acepta tenant/app del cuerpo o query. La GUC
`app.tenant_id` es una **defensa en profundidad** para las cuatro tablas tenant-scoped: se fija
con `set_config(..., true)` dentro de la transacción de `PostgresEntitlementStore` y las consultas
de evaluación también filtran por `tenant_id = @tenant_id`. Sin el GUC, RLS devuelve cero filas;
con un GUC manipulado, el filtro de la consulta y la identidad del token siguen acotando el
camino de la API. Un `platform_app` comprometido a nivel de credencial sí podría fijar la GUC para
otro tenant y leer tablas tenant-scoped, y leer el registro global; por eso el secreto del rol y
el borde de la API son parte del control. Este riesgo residual está registrado en
`docs/CLAUDE_AUDIT_FINDINGS.md` (sección de discrepancias de roles) y no se mitiga pretendiendo que
`platform.tenants` tenga RLS.

## 5. Auditoría append-only

- Tabla: `platform.entitlement_changes`.
- La fila se inserta en la **misma transacción** que el cambio de configuración.
- Incluye `actor_subject` (sujeto del operator token en F0.1), `correlation_id`, `before_state`,
  `after_state`, `change_type`, tenant/app/capability cuando aplica.
- `UPDATE`/`DELETE`/`TRUNCATE` se rechazan con un trigger; además no existen grants para ellos.
- El endpoint de lectura usa `platform_auditor`, no el rol que escribe.
- El proveedor OIDC usa la conexión `PlatformAdmin`; no hay todavía un rol PostgreSQL dedicado
  `platform_identity`. El identity provider no es todavía un rol OIDC de usuario final en la API:
  `actor_user_id` queda nulo en F0.1 y el actor temporal es `actor_subject` (por ejemplo
  `acamposve`).

## 6. Idempotencia administrativa

F0.2 agrega `platform.idempotency_keys` para todas las mutaciones `/v1/admin`:

- Clave obligatoria `Idempotency-Key` (1-128 caracteres de `[A-Za-z0-9._:-]`).
- Scope único `(operation, actor_subject, idempotency_key)`; `operation` es un identificador
  estable del caso de uso (`tenant.create`, `tenant.update`, `tenant_app.upsert`, etc.).
- El `request_hash` SHA-256 cubre operación, parámetros de ruta y body tipado. La misma clave con
  el mismo hash reproduce la respuesta original (`Idempotency-Replayed: true` y el
  `X-Correlation-ID` original); con un hash distinto devuelve
  `409 idempotency_key_conflict` sin mutar.
- La búsqueda, la mutación, la auditoría y el registro de idempotencia comparten la misma
  transacción. Un advisory lock transaccional por clave serializa reintentos concurrentes.
- TTL fijo de 24 horas. Al reutilizar una clave expirada se borra el registro vencido y se
  procesa de nuevo. Desde F0.11 un job de retención (`IdempotencyRetentionJob`, activo fuera de
  Development) purga filas vencidas con `IdempotencyRetention:IntervalSeconds` (default 3600 s) y
  `GracePeriodMinutes` (default 1440 min); la limpieza perezosa al reutilizar la clave sigue
  existiendo como camino rápido. Borrar una fila vencida permite una nueva ejecución con la misma
  clave, nunca un replay de una mutación ya purgada.
- Sólo `platform_admin` tiene `SELECT/INSERT/UPDATE/DELETE` sobre la tabla. `platform_app`,
  `platform_auditor` y `platform_audit_writer` no tienen acceso. No es una tabla append-only ni
  reemplaza la auditoría; es estado operativo de reintentos.

## 7. Verificación

Las pruebas de integración (`scripts/test-integration.sh`) cubren:

- catálogos leídos con `platform_app`;
- administración escrita con `platform_admin` y auditada;
- lectura de auditoría con `platform_auditor`;
- `INSERT` de `platform_app` rechazado;
- `UPDATE` de auditoría por `platform_admin` rechazado;
- separación de scopes `platform.admin` y `platform.audit.read`;
- replay de una mutación con la misma clave y 409 con la misma clave y un body distinto;
- concurrencia de la misma clave: un alta, un replay y ninguna fila duplicada;
- rechazo de `platform_app` y `platform_auditor` al leer `idempotency_keys`;
- `X-Correlation-ID` inválido rechazado con 400; header ausente generado.

## 8. Límites y pendientes

1. En el compose de stage el usuario bootstrap `platform_migrator` es superusuario del contenedor
   (es el usuario de inicialización de la imagen oficial). No se usa en runtime, pero debe
   reemplazarse por un owner/migrador no superusuario antes de producción.
2. Las contraseñas de los roles se inyectan por variables de entorno; no hay gestor de secretos ni
   rotación automática.
3. `platform_admin` es un rol de plataforma cross-tenant; no hay separación por tenant en la DB
   (la separación por tenant es del plano de aplicación y RLS). Un admin comprometido puede
   modificar cualquier tenant. El operator token debe tratarse como credencial de máximo privilegio.
4. No hay `platform_ro` separado para reportes; `platform_app` cubre la lectura del control plane.
5. En volúmenes ya inicializados, el init script no se ejecuta de nuevo: hay que otorgar manualmente
   `LOGIN`/contraseña a los roles nuevos.
6. La auditoría de lectura usa paginación keyset por cursor compuesto `(occurred_at, id)`:
   `occurredBefore` + `cursorId` (el índice compuesto está en `db/migrations/0006_audit_cursor_index.sql`),
   con `limit` 1-500. El binding manual rechaza parámetros duplicados/malformados con 400 estable.
7. La idempotencia no cubre lecturas ni endpoints públicos, sólo mutaciones `/v1/admin`. La
   respuesta de error no se almacena: un fallo de validación o de negocio puede reintentarse con
   la misma clave. La limpieza de claves vencidas es perezosa al reutilizar la clave y además
   periódica mediante `IdempotencyRetentionJob` (ver §6).

La autenticación administrativa temporal (operator token `op1.*`) se describe en
[ADR-001](adr/ADR-001-identity-and-sessions.md) y en [F0_1_RISKS_AND_LIMITATIONS.md](F0_1_RISKS_AND_LIMITATIONS.md).
