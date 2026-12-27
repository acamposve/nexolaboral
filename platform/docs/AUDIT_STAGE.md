# Auditoría de madurez para stage

**Fecha:** 2026-12-27  
**Alcance:** Ávila ERP, BP Laboral y Convenciones, ubicados en `~/projects`  
**Propietario:** Alex Campos Velazquez (`@acamposve`)  
**Estado:** evidencia de la auditoría fundacional (PR #1, mergeado); no modifica los repositorios auditados.

---

## 0. Cómo leer este documento

### 0.1 Qué significa "stage"

En esta auditoría, **stage** es el entorno preproductivo de una aplicación: debe poder desplegarse de
forma reproducible, operar con datos sintéticos o aprobados, tener aislamiento de datos verificable y
no requerir autorización de producción. No es producción y no autoriza datos reales.

El **stage unificado** es el objetivo descrito en
[SINGLE_DROPLET_PLAN.md](SINGLE_DROPLET_PLAN.md): las tres aplicaciones en un solo droplet con Docker
Compose, reverse proxy y toggles administrados desde la plataforma. La admisión al stage unificado es
más estricta que el stage propio de cada app.

### 0.2 Criterios

| # | Criterio | Qué se exige |
|---|---|---|
| 1 | Build y CI | Build reproducible y CI verde en el commit evaluado |
| 2 | Artefacto desplegable | Imagen/contenedor o paquete reproducible, con migraciones y configuración externa |
| 3 | Stage operativo | Entorno de stage accesible para el propietario, con proceso de despliegue y rollback |
| 4 | Aislamiento | Tenant resuelto por servidor; RLS o control compensatorio aprobado; pruebas de acceso cruzado |
| 5 | Identidad | Autenticación, sesión, autorización y revocación revisadas; sin credenciales embebidas |
| 6 | Datos | Datos sintéticos en stage; secretos fuera de Git; clasificación y retención definidas |
| 7 | Operación | Health, logs sin PII, migraciones controladas, respaldo/restauración y runbook |
| 8 | Toggles | Entitlements/flags por tenant exigibles en backend; kill switch operativo |
| 9 | Producto | Flujo principal ejecutable; UI y worker disponibles cuando el producto los requiere |

### 0.3 Veredictos

| Veredicto | Significado |
|---|---|
| **LISTA** | El propio stage de la app es operable y no hay un bloqueo crítico para su uso preproductivo |
| **CONDICIONAL** | Puede mantenerse o admitirse en stage con condiciones explícitas, compensaciones y responsables |
| **BLOQUEADA** | Falta una capacidad crítica (artefacto, UI, worker, aislamiento) que impide un stage seguro |

### 0.4 Método y límites

- Inspección de solo lectura de los tres repositorios locales: código, migraciones, `docs/`, CI y
  estado de Git.
- El estado remoto y los runs de CI se consultaron con `gh` contra GitHub.
- **No se ejecutaron builds ni tests** de las apps auditadas. Los números de tests son los reportados
  por sus documentos y por el CI; no fueron reproducidos en esta sesión.
- No se modificó ningún repositorio auditado. No se ejecutó `git fetch`, para no alterar sus refs
  locales; por eso algunos clones locales están por detrás de `origin/main` (se indica abajo).
- No se leyeron ni copiaron secretos, datos de clientes ni dumps.

### 0.5 Estado de los repositorios al 2026-12-27

| App | Local `main` | `origin/main` / remoto | CI | PRs abiertos |
|---|---|---|---|---|
| Ávila ERP | `0dc3b28` | `0dc3b28` | CI y CodeQL verdes (2026-12-25) | #51, docs ADR-016 |
| BP Laboral | `a99dfae` | `dfcbfc6` | Backend y frontend verdes (2026-12-16) | ninguno |
| Convenciones | `ad4865b` | `d8bf15d` | CI verde (2026-11-29); Ops probe verde (2026-12-27) | ninguno |

---

## 1. Resumen ejecutivo

| App | Veredicto de stage | Base principal | Condición para el stage unificado |
|---|---|---|---|
| **Convenciones** | **LISTA** | Stage HTTPS live, CI verde, Docker Compose, migraciones y RLS | **CONDICIONAL**: es single-tenant por decisión; RLS por `company_id`; Supabase externo; F-08-1 pendiente; stage detrás de `main` |
| **BP Laboral** | **CONDICIONAL** | Droplet de prueba desplegado por workflow manual; CI y 968 tests backend + 96 frontend reportados | **CONDICIONAL**: RLS no implementada; flags sólo por entorno; sin contenedor; entorno de prueba desechable y con gates de producción abiertos |
| **Ávila ERP** | **BLOQUEADA** | Núcleo .NET con RLS y CI verde, pero sin frontend, sin worker y sin artefacto desplegable | **BLOQUEADA**: falta Dockerfile/compose, frontend, worker y cableado real de flags; G1 condicional |

**Lectura rápida:** sólo Convenciones tiene un stage propio funcionando hoy. Ninguna de las tres está
lista para ser admitida tal cual en el stage unificado: faltan identidad común, tenancy de plataforma,
toggles por tenant y un contrato de despliegue uniforme. Ávila no puede iniciar stage hasta construir
su interfaz, su worker y su empaquetado.

---

## 2. Convenciones (`~/projects/convencion-aspire-ai`)

### 2.1 Evidencia

- Stack: ASP.NET Core, .NET Aspire, EF Core/Npgsql, PostgreSQL en Supabase, React + Vite + MUI,
  Supabase Auth/Storage.
- 18 proyectos en `src/`; 34 migraciones SQL; 86 archivos de test C#; 133 sentencias `create policy` en
  14 migraciones.
- Stage live en `https://138-197-15-40.sslip.io`; Caddy termina TLS; nginx y API internos; worker
  `Worker__Enabled=false`.
- Despliegue por Docker Compose y GHCR, con `Convenciones.Migrator` como one-shot.
- Hallazgos de aislamiento documentados en `docs/security/p1-008-tenant-isolation-matrix.md`.
- Producción **no aprobada**; 9 sign-offs/decisión pendientes en
  `docs/operations/owner-signoffs.md`.
- El README declara "pre-alpha"; última fecha de estado: 2026-11-22.

### 2.2 Checklist de stage

| Criterio | Resultado | Evidencia |
|---|---|---|
| Build y CI | PASA | CI verde en `main`; Ops probe verde al 2026-12-27 |
| Artefacto desplegable | PASA | `Dockerfile`, `deploy/docker-compose.yml`, imágenes por SHA |
| Stage operativo | PASA con observación | Stage existente, pero último deploy `97a2cac` (2026-11-14) frente a `main` remoto `d8bf15d` (2026-11-29) |
| Aislamiento | PARCIAL | RLS por `company_id`; `company.read_all` permite leer contenido crudo de otra compañía (F-08-1) |
| Identidad | PASA con condición | Supabase Auth; perfiles/roles/capabilities propios; no hay dimensión `tenant_id` |
| Datos | PASA | Stage con datos sintéticos; worker deshabilitado; sin autorización de producción |
| Operación | PASA con condición | Health, compose, migrator, backup/restore; backup policy y SLO pendientes de ratificar |
| Toggles | PARCIAL | Sólo `Worker__Enabled` global y cuotas/presupuestos; no hay flags/entitlements por tenant |
| Producto | PASA | Flujos MVP implementados; frontend React presente |

### 2.3 Hallazgos

| ID | Severidad | Hallazgo | Evidencia | Impacto |
|---|---|---|---|---|
| **CON-01** | Alta | El esquema es **single-tenant por decisión** (A-04); el aislamiento se expresa por `company_id`, no por `tenant_id` | `docs/database/target-schema.md` §8.2 y §11; `platform.user_profile.company_id`; `platform.current_company_id()` | No puede recibir un tenant de plataforma sin una decisión explícita de modelo y migración |
| **CON-02** | Alta | `company.read_all` concede acceso a contenido crudo de otra compañía; el propietario debe separar oversight de acceso a contenido | `docs/security/p1-008-tenant-isolation-matrix.md` F-08-1; test que fija el comportamiento actual | Un Admin/SuperAdmin puede leer documentos y convenciones de otro tenant; excede el objetivo de oversight |
| **CON-03** | Media | El stage está detrás de `main`; trabajo posterior al 2026-11-14 no está desplegado | README "Current status"; `docs/operations/deployment.md` | La evidencia de stage no cubre el commit actual; hay que redesplegar tras aprobación |
| **CON-04** | Media | Dependencias externas: Supabase Auth, PostgreSQL y Storage; RLS depende de roles y claims de Supabase | `docs/operations/deployment.md`; migraciones que usan `request.jwt.claims` y roles `app_api`/`authenticated` | Unificar en un droplet implica decidir si se mantiene Supabase o se migra identidad, base y storage |
| **CON-05** | Media | Producción no aprobada: AI quality gate, backup policy, SLO, capacidad, drill de staging, presupuesto, rotación y smoke gate | `docs/operations/owner-signoffs.md` | No es bloqueo de stage, sí de release; el worker no debe habilitarse con datos reales |
| **CON-06** | Baja | El clon local está detrás de `origin/main` y la fecha de estado del README es anterior | `ad4865b` local vs `d8bf15d` remoto; README 2026-11-22 | Riesgo de auditorías y decisiones sobre un estado viejo |

### 2.4 Veredicto

**LISTA para su propio stage.** El stage existe, es reproducible con Compose y tiene CI verde. Para
admitirla al **stage unificado** queda **CONDICIONAL** por la ausencia de `tenant_id`, el hallazgo
F-08-1 y la dependencia de Supabase. Para producción, no está aprobada y no debe tratarse como tal.

Condiciones antes de admisión al stage unificado:

1. Decidir y documentar el modelo de tenant de Convenciones (ver decisión D-01).
2. Resolver F-08-1 o aceptar explícitamente el riesgo con un control compensatorio.
3. Redesplegar `main` actual en el stage y repetir el smoke.
4. Definir el tratamiento de Supabase Auth/Storage y de las claims que usa RLS.
5. Exponer flags/entitlements por tenant, al menos para el worker y las cuotas.

---

## 3. BP Laboral (`~/projects/bp-laboral`)

### 3.1 Evidencia

- Stack: ASP.NET Core net10.0, Aspire, EF Core/Npgsql, PostgreSQL 18, React + Vite + MUI; API y SPA
  same-origin.
- 35 migraciones EF (el reporte de remediación menciona 36; ver BPL-06).
- 968 tests backend (239 unit, 52 harness, 202 integration, 475 web) y 96 tests frontend reportados
  al 2026-12-13; CI verde al 2026-12-16.
- Autenticación propia con cookie, PBKDF2, bloqueo, security stamp, trial de 30 días, antiforgery,
  CSP y bridge legacy "reset-only".
- Workflow `DO Droplet test deployment` ejecutado con éxito el 2026-12-16 (`dfcbfc6`) y en dos
  corridas anteriores; droplet de prueba desechable con PostgreSQL local, systemd, TLS loopback y
  datos sintéticos.
- `docs/migration/DO_DROPLET_TEST_DEPLOYMENT_PLAN.md` declara A-008: etapa de prueba, no producción;
  H-03/G-EVID y las re-decisiones OPS-2/3/4 siguen abiertos.
- El estado local está desactualizado: `main` local `a99dfae`, remoto `dfcbfc6`; la rama local
  `ui-redesign-saas-design-system` está en `37033ab` y tiene archivos sin trackear
  (`.github/copilot-instructions.md`, `.github/prompts/`).

### 3.2 Checklist de stage

| Criterio | Resultado | Evidencia |
|---|---|---|
| Build y CI | PASA | Backend y frontend verdes el 2026-12-16 |
| Artefacto desplegable | PARCIAL | Publicación con `dotnet publish`/rsync y systemd; no hay Dockerfile ni compose |
| Stage operativo | PASA con condición | Droplet de prueba desplegado por workflow manual; es desechable y de prueba de cliente |
| Aislamiento | PARCIAL | `tenants` + filtros EF (`HasQueryFilter`); no hay RLS en migraciones; pruebas de acceso cruzado en integration, web y test harness |
| Identidad | PARCIAL | Cookie/PBKDF2/lockout/security stamp; no se encontró MFA/TOTP; email único global y un `TenantId` por usuario |
| Datos | PASA | Datos sintéticos (A-002); secretos en GitHub Environment `do-test` y archivo del servidor |
| Operación | PARCIAL | `/alive`, `/health`, migraciones manuales, backups de ventana; sin contenedor ni proxy de borde estándar |
| Toggles | NO | Sólo `Features:*` de entorno; el arranque desplegado rechaza cualquier flag habilitado (`CONFIG_FEATURE_FLAG_ENABLED`) |
| Producto | PASA | SPA React y flujos de payroll/benefits/performance/valuación implementados y testeados |

### 3.3 Hallazgos

| ID | Severidad | Hallazgo | Evidencia | Impacto |
|---|---|---|---|---|
| **BPL-01** | Alta | No hay RLS implementada; el aislamiento se apoya en filtros globales de EF y en el contexto de aplicación | `BplaboralDbContext.HasQueryFilter`; sin sentencias de row level security en migraciones; `constitution.md` §5 y `MIGRATION_PLAN.md` piden RLS como defensa en profundidad | Un error de consulta o un acceso directo a la base no tiene la segunda barrera que exige la constitución de la app |
| **BPL-02** | Alta | Flags sólo por entorno; no hay flags/entitlements por tenant. En despliegue, cualquier flag habilitado hace fallar el arranque | `RuntimeConfigurationValidationExtensions.cs` (`FeatureFlagEnabled`); `RuntimeConfigurationOptions.EnabledFeatureFlags` | El Dashboard no puede habilitar/deshabilitar capacidades por tenant; el enforcement de toggles no existe |
| **BPL-03** | Media | El despliegue es systemd + rsync; no hay imagen Docker ni compose | Workflow `do-droplet-test-deploy.yml`; sin Dockerfile/compose en el repo | El objetivo de un droplet con Compose exige containerizar y adaptar health, migraciones, secretos y proxy |
| **BPL-04** | Media | El entorno es una **publicación de prueba de cliente**, no un stage permanente: ventana fija, datos sintéticos, acceso restringido, H-03/G-EVID abiertos | `DO_DROPLET_TEST_DEPLOYMENT_PLAN.md` §2-§5; enmienda A-008 | No puede considerarse stage de plataforma ni usarse con datos reales |
| **BPL-05** | Media | El clon local está atrasado respecto de `origin/main`; la rama local tiene commits ya integrados por PR #102 y archivos sin trackear | `main` local `a99dfae`, remoto `dfcbfc6`; rama `37033ab`; `git status` con dos rutas sin trackear | Riesgo de auditar/mergear sobre un estado viejo y de arrastrar archivos no revisados |
| **BPL-06** | Baja | Deriva documental en el conteo de migraciones: el reporte de remediación dice 36, el repo local tiene 35 archivos de migración | `docs/migration/REMEDIATION_2026-12-13.md`; `src/Bplaboral.Infrastructure/Migrations/` | Confusión en la evidencia; hay que reconciliar el número antes de citarlo como gate |
| **BPL-07** | Baja | No se encontró MFA/TOTP; la autenticación es cookie + PBKDF2 + bloqueo + security stamp | Búsqueda de MFA/TOTP en `src/` sin resultados; `AuthenticationService.cs` | El objetivo de plataforma exige MFA para roles privilegiados; falta decisión y cobertura |
| **BPL-08** | Baja | No hay catálogo destino de país/ciudad; sólo cuatro catálogos compartidos (`competencias`, `sector`, `producto/servicio`, `glosario`); el salario extranjero es un importe sin catálogo de moneda | `CatalogType.cs`; `PayrollEntry.ForeignCurrencyMonthly`; búsqueda de `paises` sólo en legacy | La plataforma debe proveer referencia geográfica/monetaria; la app no puede ser fuente común |
| **BPL-09** | Baja | El rol es un enum (`Trial`, `Customer`, `PlatformAdmin`, `TenantAdmin`) y el email es único globalmente; un `AppUser` tiene un solo `TenantId` | `AppUser.cs`; índice único de `NormalizedEmail` en `BplaboralDbContext` | Un usuario no puede pertenecer a varios tenants con la misma identidad; la federación de identidad requiere un modelo de membresía |
| **BPL-10** | Info | La documentación de A-008 todavía dice "workflow code only / not executed", pero el workflow sí se ejecutó con éxito el 2026-12-16 | `DO_DROPLET_TEST_DEPLOYMENT_PLAN.md` status vs `gh run view 49925616847` | Hay que actualizar la evidencia y distinguir "código" de "ejecución" |

### 3.4 Veredicto

**CONDICIONAL.** La aplicación tiene un stage de prueba funcional y un CI sólido, y la ruta de
despliegue está probada. Antes de operar en el stage unificado debe:

1. Implementar RLS real o aprobar un control compensatorio documentado para el aislamiento.
2. Introducir flags/entitlements por tenant y resolver la validación que hoy impide habilitarlos.
3. Containerizar la app y llevarla a Docker Compose con proxy, migraciones y backups coherentes.
4. Decidir si el entorno de prueba desechable se conserva como stage de plataforma o se reemplaza.
5. Poner al día el clon local y reconciliar la documentación de migraciones/despliegue.
6. Definir MFA para roles privilegiados y el modelo de usuario multi-tenant.

---

## 4. Ávila ERP (`~/projects/avila-erp`)

### 4.1 Evidencia

- Stack: .NET 10, ASP.NET Core Minimal APIs, EF Core/Npgsql, PostgreSQL, React (pendiente), MUI,
  OpenTelemetry.
- 20 proyectos; 43 migraciones; 119 rutas HTTP; 97 archivos de test C#; CI y CodeQL verdes el
  2026-12-25.
- Multi-tenancy fuerte: `tenant_id` + RLS forzada, roles, scopes, auditoría hash-chain, outbox,
  idempotencia, numeración, aprobaciones y lifecycle de tenant.
- **No hay frontend React** en el repositorio; el README lo declara pendiente.
- **No hay proyecto Worker** ni `BackgroundService`/`IHostedService`; existe `platform.outbox_events` y
  consumo manual desde endpoints, pero no un dispatcher.
- **No hay Dockerfile ni docker-compose**; no existe un stage desplegado.
- R1 pasó G1 de forma condicional; R2 está activo; R2-12/R2-13 y ADR-014/015/016 están pendientes de
  decisión. El PR #51 (ADR-016) está abierto y no mergeado.
- `TenantFeatureService` existe, pero no está cableado a endpoints ni comandos; no se encontraron
  usos fuera del propio servicio. El guard de suspensión no está integrado en todos los comandos
  (runbook §5).

### 4.2 Checklist de stage

| Criterio | Resultado | Evidencia |
|---|---|---|
| Build y CI | PASA | CI y CodeQL verdes el 2026-12-25 |
| Artefacto desplegable | NO | Sin Dockerfile, compose ni pipeline de publicación |
| Stage operativo | NO | No hay entorno ni runbook de despliegue de stage |
| Aislamiento | PASA | RLS forzada, registro de políticas, pruebas de catálogo y acceso cruzado |
| Identidad | PASA | Sesiones opacas, MFA TOTP, invitaciones, reset, scopes, roles por plantilla |
| Datos | PARCIAL | Sin stage; faltan decisiones de almacenamiento de documentos (`DEC-004`) y validaciones fiscales |
| Operación | PARCIAL | Runbook, health, métricas; faltan alertas reales, OTel, backups automáticos y auth de métricas |
| Toggles | NO | Tabla y servicio por tenant, sin API ni enforcement en endpoints/comandos |
| Producto | NO | React pendiente; worker ausente; flujos de outbox sin consumidor |

### 4.3 Hallazgos

| ID | Severidad | Hallazgo | Evidencia | Impacto |
|---|---|---|---|---|
| **AVL-01** | Bloqueante | No existe artefacto de despliegue: sin Dockerfile, sin compose, sin stage | Búsqueda en raíz y `src/`; README; no hay workflow de deploy | No se puede llevar a un droplet ni validar la ruta de operación |
| **AVL-02** | Bloqueante | La interfaz React no existe | README: "la interfaz React sigue pendiente"; sin directorio `frontend/` | El producto no es usable de extremo a extremo por un usuario de stage |
| **AVL-03** | Alta | No hay worker ni hosted service; el outbox no tiene despachador | Sin `BackgroundService`/`IHostedService`; `platform.outbox_events`; `OutboxWriter`; consumo manual en endpoints | Los efectos asíncronos, reintentos y jobs no tienen ejecución continua; el worker es parte de la arquitectura declarada |
| **AVL-04** | Alta | Feature flags por tenant sin cableado | `TenantFeatureService`; búsqueda de usos fuera del servicio; sin endpoints de flags; runbook: guard de suspensión no integrado en todos los comandos | El Dashboard no tendría enforcement real de toggles |
| **AVL-05** | Alta | Catálogos compartidos no implementados | Las migraciones usan `platform`, `identity`, `admin`, `inventory`, `sales`, `purchasing`, `billing`, `accounting`; no hay esquema `shared`; sólo `CurrencyCode` como allowlist; el diseño habla de `shared.countries`/`currencies` | La plataforma no puede extraer ni compartir catálogos sin construirlos; hay divergencia entre arquitectura y código |
| **AVL-06** | Media | G1 condicional, excepciones DEC-021 y R2 con decisiones abiertas | README; `docs/project-execution-plan.md`; `docs/decisions/README.md` (DEC-022…DEC-025 propuestas) | No hay autorización de producción; varias decisiones fiscales/contables y de frontera de módulos bloquean cierres |
| **AVL-07** | Media | El guard de suspensión de tenant no está integrado en todos los comandos | `docs/operations/runbook.md` §5; `TenantAccessGuard` | Un tenant suspendido podría seguir escribiendo en comandos que no lo invocan |
| **AVL-08** | Media | El PR #51 (ADR-016) está abierto; `main` no contiene la formalización de ADR-016 | `gh pr list`: #51; `git log origin/main` | La decisión de moneda/admisión comercial no está en `main`; hay que resolverla antes de citar el diseño como vigente |
| **AVL-09** | Baja | La licencia y propiedad intelectual siguen pendientes | README §9; DEC-016 | No es bloqueo técnico de stage, sí de distribución |
| **AVL-10** | Info | El clon local y `origin/main` están alineados; el CI está verde | `0dc3b28` en ambos; runs de CI/CodeQL | Buen punto de partida para el trabajo de stage |

### 4.4 Veredicto

**BLOQUEADA.** El núcleo de plataforma y aislamiento es el más maduro de los tres, pero el producto no
tiene forma desplegable: no hay UI, no hay worker y no hay contenedor ni stage. Para desbloquear se
necesita, como mínimo:

1. React/MUI y un flujo vertical usable en stage.
2. Proyecto worker y despachador de outbox con pruebas.
3. Dockerfile, compose, migraciones, health, proxy y runbook de stage.
4. Cablear `TenantFeatureService` y el guard de suspensión en middleware y comandos.
5. Implementar o extraer los catálogos compartidos que hoy sólo están en diseño.
6. Resolver ADR-014/015/016 y las decisiones R2-12 antes de cerrar el alcance de stage.

---

## 5. Hallazgos transversales

| Tema | Ávila ERP | BP Laboral | Convenciones | Consecuencia para la plataforma |
|---|---|---|---|---|
| Identidad | Sesiones propias, MFA, multi-organización | Cookie, PBKDF2, trial, un tenant por usuario, sin MFA detectado | Supabase Auth, roles/capabilities, sin membresía multi-empresa | No hay SSO ni vínculo de cuentas; la federación es una pieza a diseñar |
| Tenancy | `tenant_id` UUID + RLS | `tenant_id` bigint + filtros EF | Single-tenant; `company_id` + RLS | No hay una definición común de tenant; el mapeo de plataforma es obligatorio |
| Toggles | Tabla/servicio por tenant, sin cablear | Flags de entorno; prohibidos en despliegue | Worker global + cuotas | El Dashboard no puede gobernar capacidades hoy |
| Catálogos | Diseño `shared` sin implementar | 4 catálogos compartidos; sin país/ciudad destino | País/estado/municipio implementados | Hay que definir propiedad y servicio común de referencia |
| Auditoría | Hash-chain append-only | Auditorías por módulo, sin cadena global | `audit_entry` con RLS | Falta sumidero común y modelo de consulta para soporte |
| Documentos | Almacenamiento pendiente (DEC-004) | Filesystem local (`stored_documents`) | Supabase Storage privado | No hay política común de archivos ni retención |
| Procesos asíncronos | Outbox sin worker | Sin outbox ni background service detectado | Worker + cola + heartbeat | Cada app resuelve el asíncrono de forma distinta |
| Despliegue | Ninguno | systemd + rsync | Docker Compose + Caddy | La unificación exige containerizar dos apps y decidir el destino de Supabase |
| Estado de evidencia | Local = remoto | Local atrasado | Local atrasado | Riesgo de decisiones sobre snapshots viejos |

### 5.1 Riesgos que hay que aceptar o cerrar antes del stage unificado

1. **Aislamiento heterogéneo:** RLS forzada en Ávila, ausente en BP, por compañía en Convenciones.
2. **Identidad fragmentada:** tres modelos de autenticación y ningún vínculo de cuentas.
3. **Tenant no definido para Convenciones:** `company` no es necesariamente un tenant de plataforma.
4. **Toggles sin enforcement:** hoy el Dashboard no tiene una fuente común ni un punto de control.
5. **Catálogos duplicados:** país/ciudad/moneda no tienen un dueño único.
6. **Supabase como dependencia:** afecta el objetivo de "un solo droplet" y la operación.
7. **Ávila sin superficie desplegable:** cualquier plan de stage que la incluya depende de frontend,
   worker y contenedor.
8. **Documentación y clones desactualizados:** el estado remoto ya superó a algunos locales.

---

## 6. Decisiones que se solicitan al propietario

| ID | Decisión | Opciones | Bloquea |
|---|---|---|---|
| D-01 | Modelo de tenant de Convenciones | Añadir `tenant_id`; o aceptar `company` como tenant local con mapeo 1:1; o mantener single-tenant y no admitirla al stage unificado | Admisión de Convenciones |
| D-02 | Aislamiento de BP Laboral | Implementar RLS; o aprobar control compensatorio con pruebas y auditoría | Admisión de BP Laboral |
| D-03 | Identidad común | OIDC propio; proveedor externo; federación con vínculo de cuentas; mantener identidades locales | Shell, SSO y auditoría |
| D-04 | Catálogos de referencia | Plataforma como dueña; servicio externo; copia local sincronizada | País/ciudad/moneda y reportes |
| D-05 | Supabase | Mantenerlo como dependencia externa en stage; migrar a Postgres/Storage propios; híbrido | Topología del droplet y operación |
| D-06 | Contenedores | Dockerizar BP y Ávila; o mantener systemd para BP y contenedor para el resto | Stage unificado |
| D-07 | Enforcement de toggles | Gateway + backend (recomendado); sólo backend; sólo gateway | Dashboard y operación |
| D-08 | Stage de BP | Promover el droplet de prueba a stage de plataforma; o mantenerlo como prueba desechable | Plan de capacidad y operación |
| D-09 | Alcance de Ávila en stage | Bloquear todo hasta UI/worker; o admitir sólo API con un alcance limitado y synthetic | Priorización de trabajo |

---

## 7. Evidencia y limitaciones

- Los commits remotos se consultaron con `gh api repos/acamposve/<repo>/branches/main`; los runs de CI
  y del deploy de BP con `gh run list`/`gh run view`. No se descargaron logs con secretos.
- Los conteos de migraciones y tablas se obtuvieron de los archivos locales; los números de tests son
  los reportados por la documentación de cada app.
- El stage de Convenciones no fue probado con tráfico real en esta sesión; su estado se toma de la
  documentación operativa y del historial de CI.
- El stage de BP se verificó por la ejecución exitosa del workflow del 2026-12-16; no se inspeccionó
  el contenido de datos ni se accedió a credenciales.
- Esta auditoría no modifica ninguno de los tres repositorios ni autoriza despliegues.
