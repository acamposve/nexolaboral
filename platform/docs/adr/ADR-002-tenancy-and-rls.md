# ADR-002 — Tenancy, mapeo de Convenciones y RLS/compensación de BP Laboral

- **Estado:** Aceptado (mergeado en el PR #2); addendum F0.1 en el PR #3.
- **Fecha:** 2026-12-27
- **Decisores:** Alex Campos Velazquez (`@acamposve`)
- **Contexto relacionado:** CONSTITUTION.md §4; AUDIT_STAGE.md; COMMON_EXTRACTION_MATRIX.md.

## Contexto

Los tres productos usan "tenant" y "empresa" con significados distintos:

| Producto | Frontera actual | Clave | Aislamiento |
|---|---|---|---|
| Ávila ERP | tenant → empresa → sucursal | `tenant_id` UUID | RLS forzada + filtros |
| BP Laboral | tenant → empresa | `tenant_id` bigint (IDs legacy) | filtros EF, sin RLS implementada |
| Convenciones | single-tenant por decisión; `company` | `company_id` UUID | RLS por `company_id` |

La plataforma necesita un tenant canónico sin fusionar datos de dominio ni crear claves foráneas
entre bases. Además, el agente de IA no puede aprobar una excepción de seguridad; la decisión
debe quedar explícita y con consecuencias verificables.

## Decisión

### 1. Tenant canónico y mapeo

- El tenant canónico es un UUID de `platform.tenants`.
- Cada aplicación se registra en `platform.apps` con una clave estable (`avila`, `bplaboral`,
  `convenciones`).
- `platform.tenant_apps` mantiene el mapeo opaco `tenant_id ↔ app_id ↔ external_tenant_ref`.
  El tipo del identificador externo es texto y preserva el tipo local.
- `UNIQUE (app_id, external_tenant_ref)` impide que dos tenants de plataforma reclamen el mismo
  tenant local de una app.
- El tenant se resuelve **siempre en el servidor** a partir de un token/sesión autenticada. No se
  acepta un header, query o campo de body como fuente de verdad. En F0, `POST
  /v1/entitlements/evaluate` toma `tenant_id` y `app` del service token verificado.

### 2. Convenciones: mapeo 1:1 con `company_id`

Para F0/F1 se decide:

- Un tenant de plataforma se mapea **1:1** a una `app.company` de Convenciones.
- `external_tenant_ref` guarda el UUID de `company`.
- No se añade `tenant_id` al esquema de Convenciones en esta fase. Su RLS sigue siendo por
  `company_id` y su `platform.current_company_id()`/`can_access_company()` no cambia.
- La frontera contractual y de auditoría sigue siendo el tenant de plataforma; la app usa la
  compañía como su clave local de aislamiento.

Limitaciones y condición de revisión:

- Un tenant no puede tener más de una compañía en Convenciones durante esta fase. Si aparece esa
  necesidad comercial, se requiere un ADR posterior y una migración que añada `tenant_id` a las
  tablas relevantes, adapte las políticas RLS y migre los datos. No se simula multi-empresa
  dentro de un tenant con dos mappings.
- `company.read_all` sigue siendo una capacidad transversal que exige una decisión propia
  (hallazgo F-08-1). El mapeo 1:1 no la resuelve.
- La plataforma no copia `app.company` al control plane. Sólo guarda la referencia del mapeo.

### 3. BP Laboral: RLS obligatoria antes de multi-tenant

Se decide que BP Laboral **debe implementar RLS** sobre sus tablas tenant-scoped antes de ser
admitida como aplicación multi-tenant de la plataforma:

- Añadir `tenant_id` bigint a todas las tablas de negocio que lo requieran, con FKs compuestas y
  restricciones únicas que incluyan el tenant.
- `ENABLE` y `FORCE ROW LEVEL SECURITY`; política `tenant_isolation` que use
  `app.tenant_id` (bigint) fijado localmente por la sesión de la aplicación.
- El rol de aplicación no será dueño de las tablas y no tendrá `BYPASSRLS`.
- Los filtros EF y el contexto de aplicación se conservan como segunda barrera, nunca como la
  única. Las pruebas de acceso cruzado deben cubrir lectura, escritura, exportación, adjuntos y
  jobs.
- Los tenants de referencia 83/0/1 deben mapearse explícitamente y seguir siendo datos de
  referencia; no se mezclan con tenants de clientes.
- Migraciones por expansión, backfill por tenant y backup previo.

**Compensación temporal limitada:** el droplet de prueba actual de BP, con datos sintéticos y un
solo tenant efectivo, puede seguir operando con filtros EF mientras se implementa RLS. Esa
situación no es una autorización para un contrato multi-tenant de la plataforma. La plataforma no
emitirá tokens de servicio multi-tenant para BP ni le asignará un tenant de cliente adicional
hasta que RLS esté implementada y probada; la excepción de stage expira antes de esa admisión y
requiere aprobación del propietario.

### 4. Control plane de la plataforma

- La base de plataforma es independiente de las bases de las apps. Ninguna app recibe una
  conexión a la base de plataforma y no existen claves foráneas entre ambas.
- Las tablas tenant-scoped del control plane (`tenant_apps`, `memberships`,
  `tenant_entitlements`, `tenant_feature_flags`) tienen RLS habilitada y forzada.
- El rol `platform_app` no es dueño de las tablas, no tiene `BYPASSRLS` y sólo recibe `SELECT`.
  El API fija `app.tenant_id` localmente en la transacción; sin ese GUC, RLS devuelve cero filas.
- Las tablas globales (`tenants`, `apps`, `plans`, `feature_definitions`, `plan_entitlements`,
  `global_kill_switches`) son del control plane y sólo se consultan a través del API. La API
  filtra por el tenant resuelto; el acceso directo de una app no existe.
- Los catálogos de referencia de país/estado/municipio/moneda son datos globales de referencia, no
  tablas de negocio compartidas. Se rigen por ADR-004.

F0.1 agrega el rol `platform_admin` para la API administrativa. Las políticas RLS de las cuatro
tablas tenant-scoped del control plane permiten `current_user = 'platform_admin'` **o** el
`app.tenant_id` del rol lector. El rol `platform_app` sigue siendo sólo `SELECT` y no es miembro de
`platform_admin`, por lo que no puede reclamar el acceso cross-tenant con un GUC. El writer de
auditoría inserta en la misma transacción a través de `platform_audit_writer` (heredado por
`platform_admin`); la lectura de auditoría usa `platform_auditor`. El detalle exacto de privilegios
y conexiones está en [docs/DB_ROLES.md](../DB_ROLES.md).

### 5. Ciclo de vida y resolución

- Un tenant inactivo (`suspended`, `closing`, `closed`) no puede ejercer capacidades; el evaluador
  devuelve `tenant_not_active`. La lectura de soporte y la exportación se diseñarán aparte.
- Un mapeo `tenant_apps` inactivo o un app no registrado se rechaza con `403` y código
  `tenant_app_not_mapped`.
- La ausencia de tenant o de mapeo no se compensa con un valor por defecto ni con un tenant
  global.

## Consecuencias

- **Convenciones** queda admitida sólo con una compañía por tenant. Añadir `tenant_id` queda como
  trabajo explícito antes de un caso multi-empresa.
- **BP Laboral** no puede pasar a multi-tenant hasta implementar RLS; la etapa actual de prueba
  sigue siendo una excepción de alcance limitado.
- El control plane gana RLS real y una separación de roles, a cambio de que la API deba fijar el
  contexto de tenant en cada transacción.
- Los identificadores siguen siendo locales; la plataforma no reescribe UUID, bigint ni `company`.
- Cualquier futuro cruce de datos entre apps exige un contrato, no una FK ni un esquema compartido.

## Implementación F0

- `platform.tenants`, `platform.apps`, `platform.tenant_apps`, `platform.memberships`,
  `platform.tenant_entitlements`, `platform.tenant_feature_flags`.
- RLS forzada en las cuatro tablas tenant-scoped del control plane.
- `platform_app` con permisos de sólo lectura; la prueba manual confirmó que sin `app.tenant_id`
  no ve filas y con el GUC sólo ve las del tenant elegido.
- El evaluador resuelve tenant/app desde el service token verificado y falla cerrado si el mapeo
  no existe.
- No se modificaron Ávila, BP Laboral ni Convenciones en este PR.

## Seguimiento

1. ADR y migración para añadir `tenant_id` a Convenciones antes del caso multi-company.
2. Implementación de RLS en BP Laboral y pruebas de acceso cruzado.
3. Decisión sobre `company.read_all` (F-08-1).
4. Gestión de miembros y soporte multi-tenant en el Dashboard.
5. Pruebas de aislamiento de jobs, exportaciones y archivos por app.
