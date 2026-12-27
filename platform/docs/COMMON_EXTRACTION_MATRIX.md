# Matriz de extracción común

**Fecha:** 2026-12-27  
**Propósito:** inventariar entidades y módulos comunes de las tres aplicaciones, identificar
divergencias de esquema y riesgos de acoplamiento, y proponer qué extraer a la plataforma común y en
qué orden. No modifica los proyectos auditados.

---

## 1. Resumen

Las tres aplicaciones comparten una base tecnológica parecida (.NET + PostgreSQL + React), pero no
comparten modelo de identidad, tenancy, autorización, catálogos ni despliegue. Intentar unificar
tablas o bases sería un acoplamiento riesgoso: cada esquema tiene identificadores, jerarquías y
semántica propias.

La extracción recomendada es **por contrato**, en este orden:

1. **Plano de control de plataforma:** tenant, aplicación, mapeo tenant↔app, membresía de
   plataforma, entitlements, flags, kill switches y auditoría de cambios.
2. **Catálogos de referencia:** país, estado/municipio, moneda y eventual tipo de cambio, con API
   versionada y caché local.
3. **Federación de identidad:** un punto de identidad para el shell y vínculo de cuentas locales, sin
   fusionar tablas de usuarios ni contraseñas.
4. **Auditoría y notificaciones comunes** como consumidores, no como dueños de los datos de dominio.
5. **Servicios de soporte** (billing, almacenamiento documental, jobs) sólo cuando exista un caso de
   uso y un ADR.

No se debe extraer el dominio: ventas, inventario, contabilidad, nómina, beneficios, convenciones,
negociación, comparación y publicación siguen viviendo en cada aplicación.

---

## 2. Inventario de entidades y módulos comunes

| Capacidad | Ávila ERP | BP Laboral | Convenciones | Decisión preliminar |
|---|---|---|---|---|
| **Login / autenticación** | Sesiones opacas propias, MFA TOTP, invitaciones, reset y verificación de email | Cookie de sesión, PBKDF2, trial de 30 días, bloqueo, registro, security stamp, bridge legacy reset-only | Supabase Auth (GoTrue), JWT, bootstrap de un SuperAdmin, invitaciones | Federar; no unificar almacenes de contraseñas |
| **Sesión / tokens** | Sesión opaca con hash; selección y cambio de tenant; step-up | Cookie HttpOnly + antiforgery; sin token en storage del navegador | Access token en memoria + refresh gestionado; rol y claims de Supabase | Interfaz OIDC/SSO a futuro; sesiones locales por app |
| **Usuarios** | `identity.users` (`uuid`) + `identity.memberships` | `app_users` (`bigint`), un `TenantId` por usuario | `platform.user_account` (`uuid` = `sub` de Supabase) | Vínculo de cuentas por identificador estable; no copiar usuarios |
| **Membresía / tenant** | `identity.memberships` (user↔tenant↔rol), cambio de tenant | `user.TenantId`; sin membresía múltiple; email único global | `user_profile.company_id` opcional; sin membresía multiempresa | Plataforma debe modelar membresía usuario↔tenant; cada app adapta su modelo |
| **Tenant** | `platform.tenants` (`uuid`), `tenant_settings`, lifecycle | `tenants` (`bigint` legado; kinds `Customer`/`ReferenceTest`; tenants 83/0/1 de referencia) | **No existe**: schema single-tenant por decisión (A-04); `app.company` es el alcance | Registro central con `external_tenant_ref` opaco |
| **Empresa** | `admin.companies` + `admin.branches`; tenant-scoped | `companies` (`bigint`) bajo tenant; onboarding | `app.company` (`uuid`), con país/estado/municipio y clasificaciones | No fusionar el maestro de empresas; mapear |
| **Roles** | Roles por plantilla en código (`member`, `admin`, `owner`) + `access_scopes`; no hay tablas de roles/permisos | Enum `UserRole` (`Trial`, `Customer`, `PlatformAdmin`, `TenantAdmin`) + catálogo de políticas | `platform.role`, `platform.capability`, `role_capability`, `user_role` | Roles y permisos de dominio quedan locales; la plataforma lleva identidad/tenant/entitlements |
| **Permisos / alcance** | Permisos por constante + scopes company/branch/warehouse; soporte auditable | Políticas recurso/acción con default deny; scopes por departamento; 30 flags legacy como insumo de migración | Capabilities `resource.action`; alcance por `company_id`; `company.read_all` transversal | Catálogo de capacidades de plataforma separado del de cada app |
| **País** | Diseño `shared.countries`; **no implementado** en migraciones | Legacy `empresas.id_pais`/`paises`; sin tabla destino | `app.country` implementado (código ISO-2, nombre único) | Extraer a plataforma; Convenciones es la única implementación real |
| **Ciudad / estado / municipio** | Diseño `shared.calendar_days`/catálogos; **no implementado** | No hay tabla destino; sólo legacy | `app.state`, `app.municipality` implementados con jerarquía y FKs compuestas | Extraer a plataforma con jerarquía país→estado→municipio |
| **Moneda** | `CurrencyCode` (allowlist ISO 4217); diseño `shared.currencies`/tasas no implementado | Importe extranjero separado en nómina (`ForeignCurrencyMonthly`); sin catálogo | Sin catálogo; costos de IA en USD | Extraer catálogo ISO y tasas versionadas; no extraer montos de dominio |
| **Catálogos maestros** | Sin catálogo común implementado | `catalog_items` con 4 catálogos compartidos (competencias, sector, producto/servicio, glosario) del tenant de referencia 83 | Taxonomía de comparación, sectores, tipos, actividades | Mantener catálogos de dominio locales; compartir sólo referencia transversal |
| **Auditoría** | `platform.audit_events` append-only con hash-chain; `support_access_grants` | Auditorías por módulo (empresa, usuarios, períodos, bandas, beneficios, exportaciones); sin cadena global | `platform.audit_entry` append-only con RLS; actor, módulo, entidad, cambios, correlación | Sumidero/contrato común; auditoría local sigue siendo la fuente de dominio |
| **Documentos / archivos** | Almacenamiento pendiente de decisión (`DEC-004`); no hay módulo implementado | `stored_documents` (metadatos) + filesystem local, fuera del web root | `platform.document` + Supabase Storage privado, URLs firmadas, borrado de objetos | No unificar storage en P0; política común por tenant y por app |
| **Jobs / outbox** | `platform.outbox_events` y consumo manual desde endpoints; sin worker | Sin outbox ni `BackgroundService` detectado; importaciones por staging/cuarentena | Worker, cola, `processing_run`, intentos, heartbeat y cuotas | Cada app conserva su asíncrono; contrato común de contexto tenant |
| **Feature flags** | `platform.feature_flags` por tenant + servicio; sin API ni enforcement | `Features:*` de entorno; en despliegue no se permite ninguno habilitado | `Worker__Enabled` global y cuotas por empresa; presupuestos de IA | Extraer el plano de control; adaptar cada app |
| **Entitlements / planes** | `tenant_lifecycle.plan_code` y `usage_counters`; no hay catálogo de planes | Trial de 30 días; sin planes ni entitlements | `company_quota` (documentos/páginas/tokens) y `ai_budget` | Extraer entitlements de plataforma; mapear cuotas locales |
| **Aprobaciones** | `platform.approval_rules`, `approval_requests`; aprobador ≠ solicitante | No se encontró módulo común | Sign-offs operativos fuera de la app; no es workflow de dominio | No extraer en P0; posible motor genérico futuro |
| **Numeración / idempotencia** | `document_sequences`, `idempotency_keys`; outbox | No se encontraron tablas equivalentes | Identificadores/processing; sin servicio común | Mantener local; no extraer |
| **Notificaciones** | No se encontró módulo común | No se encontró módulo común | No se encontró módulo común | Extraer sólo cuando haya un caso real (email/in-app) |
| **Despliegue** | Sin artefacto | systemd + rsync | Docker Compose + Caddy | Unificar el mecanismo, no el código de dominio |

---

## 3. Divergencias de esquema

| Dimensión | Ávila ERP | BP Laboral | Convenciones | Riesgo |
|---|---|---|---|---|
| **Tipo de tenant** | UUID | `bigint` (preserva IDs legacy; tenants de referencia 83/0/1) | No existe; `company_id` UUID | Alto: no hay una clave común; el mapeo no puede asumir tipo ni unicidad |
| **Jerarquía de tenancy** | Tenant → empresa → sucursal → almacén | Tenant → empresa; departamentos como scope | Compañía (y tenancy single-tenant) | Alto: "tenant", "empresa" y "compañía" no significan lo mismo |
| **Usuario** | UUID; varias membresías/tenants | `bigint`; un tenant; email único global | UUID (`sub` de Supabase); `user_profile.company_id` opcional | Alto: identidad y membresía no encajan sin traducción |
| **Autenticación** | Sesiones opacas, MFA | Cookie + PBKDF2 + antiforgery | JWT gestionado por Supabase | Alto: no hay SSO ni sesión compartida |
| **Autorización** | Roles por plantilla + scopes en código | Enum + catálogo de políticas recurso/acción | Roles/capabilities en base + RLS | Alto: la misma acción tiene nombres y granularidad distintos |
| **Aislamiento** | RLS forzada en tablas de negocio | Filtros EF globales; sin RLS | RLS por `company_id` | Crítico: no hay una garantía homogénea |
| **RLS y roles** | Rol `avila_app` sin `BYPASSRLS`; roles separados | Sin RLS; la base se usa como usuario de aplicación | Roles `app_api`/`authenticated`; RLS usa `request.jwt.claims` | Alto: los mecanismos no son portables sin adaptación |
| **Nomenclatura** | `snake_case` en el esquema | Columnas/tablas en PascalCase dentro de identificadores citados por EF | `snake_case` | Medio: migraciones, reportes y herramientas no son intercambiables |
| **Identificadores** | UUID (generados por la aplicación) | `bigint` con secuencias; IDs legacy preservados | UUID (`gen_random_uuid`) y `bigint` identity para auditoría | Medio: no se pueden asumir PK comunes |
| **Fechas** | `timestamptz` UTC | `timestamptz` UTC | `timestamptz` UTC | Bajo: convención compatible |
| **Auditoría** | Hash-chain, append-only | Tablas por módulo, sin cadena global | Tabla única append-only, con RLS | Medio: falta un denominador común de consulta |
| **Feature flags** | Tabla por tenant | Variables de entorno | Variable global + cuotas | Alto: no hay un contrato común |
| **Almacenamiento** | Pendiente | Filesystem local | Supabase Storage | Medio: políticas de retención y acceso distintas |
| **Migraciones** | EF Core por contexto/módulo | EF Core único | SQL versionado + migrador propio | Medio: el despliegue unificado debe soportar ambos procesos |
| **Concurrencia** | `row_version` | `xmin` de PostgreSQL | No se identificó un mecanismo común en la muestra | Bajo/medio: no afecta a la extracción de identidad, sí al contrato de datos |

La divergencia no es un defecto por sí misma: cada esquema responde a su dominio. El problema surge si
se intenta compartir tablas, unir usuarios o asumir que una compañía de una app es el tenant de otra.

---

## 4. Riesgos de acoplamiento

| ID | Riesgo | Severidad | Por qué | Mitigación |
|---|---|---|---|---|
| **R-01** | Compartir tablas o bases entre aplicaciones | Crítico | Acopla ciclos de migración, rompe límites de dominio y amplía el radio de fuga | Una base/esquema por app; contratos HTTP/eventos; sin FKs cruzadas |
| **R-02** | Unificar usuarios y contraseñas | Crítico | Los tres modelos de identidad y sesión son incompatibles; un error expone cuentas | Federar identidad; vínculo por `sub`; no migrar contraseñas en bloque |
| **R-03** | Asumir que `company` = `tenant` | Crítico | Convenciones es single-tenant; Ávila distingue tenant y empresa; BP anida empresa en tenant | Definir el mapeo y la jerarquía antes de admitir apps |
| **R-04** | RLS heterogénea | Alto | Un app sin RLS puede filtrar datos si se comparte infraestructura o credenciales | Aislamiento por base/rol; RLS obligatoria o control compensatorio aprobado; pruebas cruzadas |
| **R-05** | Identidad sin membresía común | Alto | Un usuario puede existir en dos apps con roles distintos sin vínculo ni revocación común | Plataforma modela membresía; cada app conserva roles locales |
| **R-06** | Toggles sin enforcement | Alto | El Dashboard podría "vender" o "apagar" una capacidad sin efecto real | Doble evaluación gateway + backend; auditoría; pruebas de denegación |
| **R-07** | Catálogos duplicados de país/ciudad/moneda | Medio-alto | Reportes y validaciones divergen; migrar datos después será caro | Servicio de referencia versionado; copias locales con sincronización |
| **R-08** | Almacenamiento documental fragmentado | Alto | Archivos con controles distintos (filesystem, Supabase, pendiente) y retención no homogénea | Política común por tenant; prefijos/ACL; revisar legal antes de compartir |
| **R-09** | Jobs y outbox sin tenant explícito | Alto | Un job puede leer/escribir datos de otro tenant si el contexto se pierde | Tenant en payload; contexto propio; RLS; pruebas de fuga |
| **R-10** | Auditoría no comparable | Medio | Soporte no puede reconstruir una acción transversal; eventos incompletos | Envelope común y sumidero; conservar auditoría local |
| **R-11** | Datos legacy y tenants de referencia (83/0/1) | Medio | Los IDs son evidencia y no clientes; mezclarlos con tenants de plataforma confunde permisos | Mapeo explícito; aislamiento de datos de referencia; reglas de no acceso de clientes |
| **R-12** | Despliegue y secretos heterogéneos | Medio | systemd, Compose, Supabase y archivos de entorno conviven con controles distintos | Un compose/edge para stage; secretos por archivo/secret store; roles de BD separados |
| **R-13** | Contratos sin versión | Medio | Un cambio de API rompe el shell o a otra app | `/v1` versionado; tipos OpenAPI; prueba de contrato |
| **R-14** | Dependencia de Supabase para RLS | Medio | La identidad y el aislamiento de Convenciones usan claims/roles de Supabase | Decidir si Supabase es dependencia de plataforma o se migra; adaptar claims si se federaliza |

---

## 5. Qué extraer, en qué orden y con qué dueño

### 5.1 P0 — Plano de control (primero)

| Pieza | Dueño | Contrato mínimo | Por qué primero |
|---|---|---|---|
| Registro de tenants y aplicaciones | Plataforma | `tenant_id`, estado, plan, `tenant_apps` con `external_tenant_ref` | Es la base de aislamiento y de cualquier mapeo |
| Membresía de plataforma | Plataforma | usuario platform ↔ tenant ↔ estado | Permite SSO y soporte sin copiar usuarios |
| Entitlements/planes | Plataforma | capability, plan, vigencia, origen | Habilita el Dashboard y el enforcement |
| Feature flags y kill switches | Plataforma | flag por tenant/cohorte, vigencia, auditoría | Evita "toggles" decorativos |
| Auditoría de cambios de plataforma | Plataforma | actor, tenant, cambio, antes/después, motivo | Trazabilidad de decisiones comerciales y de soporte |
| Envelope de auditoría de apps | Plataforma + apps | evento con tenant, app, actor, entidad, acción, correlación | Permite vista de soporte sin unificar tablas |

### 5.2 P1 — Referencia y observabilidad

- Servicio de catálogos: países, estados, municipios, monedas, tasas versionadas. Convenciones ya
  tiene país/estado/municipio; puede aportar el modelo inicial. BP y Ávila lo consumen.
- API de auditoría y consulta de eventos.
- Identidad federada: OIDC para el shell; adaptadores por app; vínculo de cuentas. No se fusionan
  contraseñas.
- Contrato de salud y versión de cada app para el Dashboard.

### 5.3 P2 — Soporte común (sólo con caso de uso)

- Billing/suscripciones (requiere decisión de producto y fiscal).
- Almacenamiento documental común o política común por app.
- Motor de notificaciones.
- Scheduler/jobs de plataforma.
- Aprobaciones genéricas.

### 5.4 Lo que no se extrae

- Maestro de empresas: cada app tiene su modelo y sus atributos fiscales/comerciales. La plataforma
  puede guardar el "contrato" y el mapeo, no una copia del maestro.
- Usuarios y contraseñas: se vinculan, no se copian.
- Roles y permisos de dominio: la plataforma no debe convertirse en un RBAC gigante que ignore las
  diferencias de negocio.
- Datos de dominio: ventas, inventario, contabilidad, nómina, beneficios, desempeño, convenciones,
  negociación, comparación, publicación.
- Cualquier tabla que obligue a un join entre bases.

---

## 6. Modelo común propuesto (borrador)

```text
platform.tenants
  id uuid, name, status, plan_code, created_at

platform.apps
  id, key, name, status

platform.tenant_apps
  tenant_id uuid, app_id, external_tenant_ref text, status

platform.platform_users
  id uuid, email, display_name, status

platform.platform_memberships
  user_id uuid, tenant_id uuid, status, role_template

platform.feature_definitions
  key, app_id, default_enabled, kind

platform.plan_entitlements
  plan_code, capability_key

platform.tenant_entitlements
  tenant_id, capability_key, status, effective_from, expires_at, source

platform.tenant_feature_flags
  tenant_id, feature_key, enabled, effective_from, expires_at

platform.global_kill_switches
  key, enabled, reason, updated_by, updated_at

platform.entitlement_changes
  id, actor, tenant_id, change, before, after, reason, created_at
```

Reglas:

- `external_tenant_ref` es texto opaco: conserva UUID, entero o referencia de compañía sin forzar un
  tipo.
- El `plan_code`/entitlement es comercial; no es un permiso de usuario.
- Las apps reciben tenant/entitlements por token o por consulta autenticada. Un header sin firmar no
  es fuente de verdad.
- La plataforma no guarda contraseñas, tokens de sesión ni datos de dominio.

---

## 7. Fases de extracción (propuesta)

| Fase | Resultado | Salida verificable |
|---|---|---|
| **0. Contratos y mapeo** | Definir tenant de plataforma, `tenant_apps` y membership; mapear las apps sin mover datos | Tabla de mapeo aprobada y ADR |
| **1. Control plane y flags** | Registro, planes, entitlements, flags, kill switches, auditoría y Dashboard mínimo | Toggle denegado en backend; auditoría de cambios; pruebas |
| **2. Referencia** | Servicio de país/estado/municipio/moneda | App consumidora con caché y fallback controlado |
| **3. Identidad federada** | Shell OIDC y vínculo de cuentas; cada app conserva su sesión | Login cruzado sólo con membresía válida; revocación probada |
| **4. Stage unificado** | Compose/proxy/droplet y observabilidad | Aplicaciones conviviendo sin acceso cruzado de datos |
| **5. Soporte opcional** | Billing, storage, notificaciones, scheduler | Sólo con ADR y caso de uso real |

El orden es deliberadamente incremental. No se debe iniciar por "unificar la base" ni por mover
usuarios; esas son las decisiones más difíciles y con más riesgo de fuga.

---

## 8. Contratos mínimos recomendados

- **Tenant context:** la app obtiene tenant y app desde un token/consulta autenticada; nunca desde un
  parámetro libre del cliente.
- **Entitlements:** endpoint de evaluación por lote con versión, fuente y vigencia; la app cachea con
  TTL corto y falla cerrado.
- **Auditoría:** evento con `tenant_id`, `app_id`, `actor_id`, `entity_type`, `entity_id`, `action`,
  `occurred_at`, `correlation_id`, `outcome`; sin secretos ni PII innecesaria.
- **Referencia:** catálogo versionado con `etag`/versión; la app guarda copia local con fecha de
  sincronización.
- **Health/versión:** `GET /health` y `GET /version` por app para el Dashboard; no exponer detalles
  internos en el borde público.
- **Versionado:** prefijo `/v1`; cambios incompatibles por nueva versión; OpenAPI como contrato.

---

## 9. Decisiones abiertas

| ID | Decisión | Impacto |
|---|---|---|
| E-01 | ¿Tenant de plataforma = company de Convenciones o se añade tenant? | Modelo de datos y RLS de Convenciones |
| E-02 | ¿BP implementa RLS o se acepta control compensatorio? | Aislamiento y admisión |
| E-03 | ¿La identidad común es OIDC propio, externo o federación simple? | Shell, sesiones y soporte |
| E-04 | ¿La plataforma posee los catálogos de país/ciudad/moneda? | Consistencia y migraciones |
| E-05 | ¿Se extrae el maestro de empresas o sólo el mapeo contractual? | Riesgo de acoplamiento de dominio |
| E-06 | ¿Qué pasa con Supabase (Auth, DB, Storage) en stage y producción? | Topología y operación |
| E-07 | ¿Se extraen auditoría/notificaciones o sólo se consumen? | Costo y alcance del control plane |
| E-08 | ¿Cómo se tratan los tenants de referencia 83/0/1 y los datos legacy? | Permisos, migración y soporte |
| E-09 | ¿Qué rol juega el Dashboard en aprobaciones de cambio de plan? | Seguridad y segregación de funciones |

---

## 10. Limitaciones

Esta matriz se basa en código, migraciones y documentación disponibles al 2026-12-27. No incluye
todos los campos de cada tabla ni un diagrama ER completo; su objetivo es decidir la frontera de
extracción. Cualquier extracción de datos reales requiere un ADR, un plan de migración, pruebas de
acceso cruzado y aprobación del propietario.
