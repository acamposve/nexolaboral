# Roadmap de convergencia: SDK versionado → monorepo → un solo stack en un droplet

**Fecha:** 2026-12-29
**Estado:** registro de decisión técnica y plan por fases. **No ejecutado.** Este documento no
mueve repositorios, no crea infraestructura y no cambia `avila-erp`, `bp-laboral` ni
`convencion-aspire-ai`. Durante el cierre de F1 se mantienen los **4 repositorios separados**.

**Invariantes que ninguna fase relaja** (`CONSTITUTION.md`, ADR-001..ADR-004, `docs/DB_ROLES.md`):

- PostgreSQL único como motor (18), **sin Supabase**; una base y roles propios por app y por la
  plataforma.
- Tenant resuelto **por el servidor** (token firmado / sesión), nunca por campos del cliente.
- **Fail-closed** ante cualquier error, configuración incompleta o kill switch.
- **Cero tablas compartidas y cero FKs entre apps**; la integración entre apps y plataforma es
  sólo por API versionada.
- Kill switches nunca cacheados; caché de decisiones permitidas ≤ 60 s.

Unificar repositorios o droplet es una decisión de **empaquetado y operación**, no de modelo de
datos: un monorepo no autoriza importar el `DbContext`, las migraciones ni las entidades de otra
app. Eso se hace cumplir con reglas de arquitectura (fase 3) además de revisión.

---

## Fase actual (F1): 4 repos + 1 droplet de plataforma

| Repo | Rol | Consumo del SDK hoy |
|---|---|---|
| `acamposve/nexolaboral-platform` | Control plane, SDK .NET/TS, OpenAPI, stack `deploy/compose.stage.yml` | Fuente |
| `acamposve/convencion-aspire-ai` | App (worker gateado por `convenciones.worker.process`) | Copia vendoreada de `EntitlementsClient.cs` @ `c0cd888` (PR #175) |
| `acamposve/avila-erp` | App (command guards por módulo) | Copia vendoreada @ `c0cd888` (PR #52) |
| `acamposve/bp-laboral` | App (RLS + gate) | Copia vendoreada en PR #103 (**abierto** al 2026-12-29) |

Características:

- Un droplet de stage con el stack de plataforma detrás de Caddy (`platform-edge`), verificado
  con `docs/F1_STAGE_SMOKE_RUNBOOK.md`. Las apps siguen en sus despliegues actuales y llaman a la
  plataforma por HTTP.
- CI independiente por repo. El contrato compartido se fija con
  `docs/SDK_INTEGRATION_CONTRACT.md` + OpenAPI + tests en cada repo.
- **Problema principal: drift.** Tres copias del cliente con cabecera de procedencia; cualquier
  cambio del SDK exige re-vendorear a mano en tres repos y actualizar tres documentos. No hay
  señal automática de que una copia quedó atrás.

Salida de la fase (criterios para pasar a la intermedia):

1. Smoke F1 completo en stage con evidencia (runbook §1–§7).
2. Las tres apps integradas al gate en su `main` (falta bp-laboral #103).
3. Ningún cambio de contrato del SDK pendiente de propagar.

Mitigación de drift mientras dure la fase (sin tocar las apps desde este repo): cada app conserva
la cabecera `Vendored from acamposve/nexolaboral-platform@<sha>`; al cambiar el SDK aquí, el PR
de plataforma lista explícitamente las copias afectadas en su documento de riesgos.

---

## Fase intermedia: paquetes SDK versionados (cortar el drift)

Objetivo: que las apps **referencien** el SDK en lugar de copiarlo, sin mover todavía los repos.

### Empaquetado

| SDK | Paquete | Registro | Versionado |
|---|---|---|---|
| .NET (`sdk/dotnet/NexoLaboral.Entitlements.Client`) | `NexoLaboral.Entitlements.Client` | GitHub Packages (NuGet) de `acamposve` | SemVer; `1.0.0` = contrato actual de `c0cd888` |
| TypeScript (`sdk/typescript`) | `@acamposve/entitlements-client` | GitHub Packages (npm) | SemVer, misma línea de versión que .NET |

Reglas:

- **Un tag por release** en `nexolaboral-platform` (`sdk-v<semver>`) dispara un workflow que
  construye, testea (mismos jobs SDK .NET/TS de CI), empaqueta y publica. Sin publicación desde
  máquinas locales.
- **SemVer estricto ligado al contrato:** cambios en semántica de caché, kill switch, fail-closed
  o forma de `EntitlementDecision` ⇒ versión mayor. La versión mayor del SDK corresponde a la
  versión de la API (`/v1`).
- Paquetes **deterministas y firmados por procedencia**: `ContinuousIntegrationBuild`,
  SourceLink, `package-lock`/`packages.lock.json` en los consumidores, y atestación de build de
  GitHub (provenance) en el release.
- El namespace actual se mantiene (`NexoLaboral.Entitlements.Client`). Las apps adaptan su capa
  propia (`WorkerEntitlementGate`, `PlatformEntitlementGate`, guards) sobre el paquete; esas capas
  **no** se mueven al SDK, porque son reglas de cada app.

### Migración por app (un PR por repo, en el repo de la app)

1. Agregar la referencia al paquete con versión **fijada** (`1.0.0`, sin rangos flotantes).
2. Borrar la copia vendoreada y la cabecera de procedencia; ajustar `using`/imports.
3. Mantener los tests de gate/guard de la app (ahora contra el paquete).
4. Activar alerta de actualización (Dependabot/Renovate) **sólo** para el paquete del SDK.

### Control de drift

- Workflow programado en `nexolaboral-platform` que consulta la versión del SDK referenciada en
  cada repo de app (lectura de `Directory.Packages.props` / `package.json` por API de GitHub) y
  abre un issue si alguna queda más de una versión menor atrás o en una mayor anterior.
- Hasta migrar las tres apps, el job también compara el hash de las copias vendoreadas restantes
  contra el blob del commit declarado en su cabecera.

Criterios de salida: las tres apps consumen el paquete; no queda ninguna copia vendoreada; dos
releases del SDK propagados sin edición manual de código copiado.

**Estado (2026-12-30, PRs #176/#104/#54 mergeados): fase intermedia CERRADA.** Las tres apps
consumen `NexoLaboral.Entitlements.Client 1.0.0` por `PackageReference` con versión fijada; no
queda ninguna copia vendoreada en `main` (evidencia en `docs/F0_22_RISKS_AND_LIMITATIONS.md`).
Pendiente del criterio de salida: propagar un segundo release del SDK sin edición manual (el
primero, `sdk-v1.0.0`, ya se consumió por paquete en las tres apps). El control de drift deja de
comparar blobs vendoreados y pasa a vigilar la versión referenciada por app.

Riesgos: autenticación de GitHub Packages en CI/Docker builds de cada app (token de lectura de
paquetes como secreto de CI, nunca en imagen); disponibilidad del registro (mitigar con caché de
restore en CI). CI resuelto en los 3 PRs (`GITHUB_TOKEN` + `packages: read`); los builds Docker
de stage requieren el token como **BuildKit secret** por app (pendiente).

---

## Fase futura: monorepo con path filters y un solo stack en el droplet

Objetivo: un repositorio y un proyecto Compose para plataforma + tres apps, preservando el
aislamiento de datos y de ownership.

### Estructura propuesta

```text
nexolaboral/
  platform/
    api/                 # hoy src/platform-api
    dashboard/           # hoy src/dashboard
    db/                  # hoy db/ (migraciones, roles, seeds)
    docs/                # hoy docs/ y docs/adr/
  packages/
    sdk-dotnet/          # hoy sdk/dotnet (paquete NexoLaboral.Entitlements.Client)
    sdk-ts/              # hoy sdk/typescript (@acamposve/entitlements-client)
  apps/
    convenciones/        # hoy convencion-aspire-ai
    bp-laboral/          # hoy bp-laboral
    avila-erp/           # hoy avila-erp
  infra/
    compose/             # hoy deploy/ (compose.stage.yml, Caddyfile.stage, stage-f1/)
  .github/workflows/     # un workflow por componente con path filters
  CODEOWNERS
  CONSTITUTION.md        # raíz: constitución, ADRs y DB_ROLES en docs/ raíz del monorepo
```

### Migración de repos

- Importar cada repo **con historia** (`git subtree add` o `git filter-repo --to-subdirectory-filter`)
  en su carpeta; el repo original queda archivado en modo lectura con un README que apunta al
  monorepo. Issues y PRs abiertos se cierran o migran antes de importar.
- Un repo por vez, empezando por el de menor superficie de CI; cada importación es un PR propio
  con su matriz en verde.
- Las apps pasan a referenciar el SDK por `ProjectReference` / workspace npm, pero **la versión
  SemVer del SDK se mantiene**, de modo que el contrato sigue siendo explícito.

#### Orden de importación (RFC operativo)

Método recomendado: `git filter-repo --to-subdirectory-filter <dir> --force` sobre un **clon
fresco** de cada repo (preserva autoría y fechas, reescribe las rutas de forma determinista y
evita el historial de merge de subtree); `git subtree add` es la alternativa sin reescribir SHA,
a costa de un historial menos limpio por carpeta. En ambos casos se importa **con historia
completa** y el repo original se archiva en modo lectura.

Orden propuesto (de menor a mayor superficie de CI y riesgo):

1. `bp-laboral` → `apps/bp-laboral/` (menor superficie de CI; RLS + gate ya merged en PR #103).
2. `avila-erp` (matriz de tests grande pero sin worker; PR #53 cerró el pendiente de DI).
3. `convencion-aspire-ai` (worker con Aspire; mayor superficie, se importa al final).
4. `nexolaboral-platform` se importa al final como `platform/` + `packages/` + `infra/compose/`
   (es el repo anfitrión del monorepo: su historia queda como la rama principal y los demás se
   le agregan).

Pasos por repo (repetibles, un PR de importación por repo):

```text
1. Congelar merges en el repo origen (branch protection en modo lectura).
2. git clone --mirror <repo> && git filter-repo --to-subdirectory-filter apps/<app>
3. En el monorepo: git remote add <repo> ../<repo>-filtered && git fetch <repo>
   && git merge --allow-unrelated-histories <repo>/main   (o git subtree add --prefix=...)
4. Mover workflows de la app a .github/workflows/app-<x>.yml con path filters.
5. PR propio con la matriz del componente en verde + smoke de la app contra stage.
6. Archivar el repo original (read-only) con README que apunta al monorepo.
```

#### CODEOWNERS propuesto

```text
# Ownership por carpeta: el owner de cada app aprueba su carpeta; la plataforma y el SDK
# requieren al owner de plataforma. Los cambios transversales (CONSTITUTION.md, infra/)
# requieren doble aprobación.
/platform/               @acamposve
/packages/               @acamposve
/infra/                  @acamposve
/apps/avila-erp/         @acamposve
/apps/bp-laboral/        @acamposve
/apps/convenciones/      @acamposve
/CONSTITUTION.md         @acamposve
/CODEOWNERS              @acamposve
```

(Con un solo owner hoy, CODEOWNERS fija la intención de ownership por carpeta; al incorporar
mantenedores por app, cada línea se reparte y la revisión requerida por carpeta entra en vigor
con branch protection.)

#### CI con path filters (detalle de implementación)

- Un workflow por componente con `on.push.paths` (o un único workflow con `dorny/paths-filter`
  para jobs condicionales); los checks requeridos se configuran por ruta en branch protection.
- `packages/sdk-*/**` dispara además los tests de las tres apps (consumidores): el drift de
  contrato se detecta en el PR que lo causa, no en el despliegue.
- `infra/compose/**` dispara `compose config`, `caddy validate`, `validate-env.sh --self-test` y
  `verify-admin-allowlist.sh` (los jobs de borde ya existentes en esta plataforma).
- El workflow `sdk-release.yml` (tags `sdk-v*`) se mantiene idéntico: en el monorepo sigue
  publicando desde `packages/sdk-*` con el mismo tag `sdk-v<semver>`.

### CI con path filters

| Workflow | Dispara con cambios en | Jobs |
|---|---|---|
| `platform` | `platform/**`, `sdk/**` | Build Release `-warnaserror`, format, unit, integration PG18, migraciones, Redocly, dashboard |
| `sdk` | `sdk/**` | SDK .NET + SDK TS; además dispara los tests de **todas** las apps (consumidores) |
| `app-avila` / `app-bplaboral` / `app-convenciones` | `apps/<app>/**`, `sdk/**` | La matriz actual de cada app, sin cambios |
| `deploy-stage` | `deploy/stage/**` | `compose config`, `caddy validate`, `validate-env.sh --self-test`, `verify-admin-allowlist.sh` |

Checks requeridos por ruta (branch protection + CODEOWNERS por carpeta), para que un cambio en
una app no espere la CI de otra y para que el owner de cada app siga aprobando su carpeta.

### Reglas de arquitectura que reemplazan la frontera del repo

- Test de arquitectura en cada app: ningún proyecto de `apps/<x>` referencia proyectos de
  `apps/<y>` ni de `platform/` salvo el SDK.
- Ningún código de una app abre conexión a la base de otra (cadenas de conexión y roles por app;
  `docs/DB_ROLES.md` se extiende a una base por app).
- Lint de migraciones: una migración sólo puede tocar el esquema de su propia app; FKs entre
  bases son imposibles por diseño (bases separadas) y se rechazan en revisión.

### Un solo stack en el droplet

Topología: la de `docs/SINGLE_DROPLET_PLAN.md` §2 (Caddy único en 80/443, redes `edge`,
`platform`, una red de app y una de datos por app; una instancia PostgreSQL 18 con una base y un
rol por app; sin puerto de base publicado). Condiciones adicionales para encenderlo:

- Imágenes construidas en CI y referenciadas por SHA; nada se construye en el droplet.
- Recursos por servicio (`mem_limit`/`cpus`) y alertas de disco/memoria: un worker de una app no
  puede dejar sin memoria a la plataforma.
- Backups por base y restauración probada por app, independiente de las demás.
- Smoke del runbook F1 ampliado con un bloque por app y el kill switch `*` probado contra las tres.
- Rollback por servicio (`docker compose up -d <servicio>` con el SHA anterior) sin redeploy del
  resto.

Criterios de entrada: fase intermedia cerrada; Ávila y BP Laboral con imágenes de contenedor;
dimensionamiento del droplet medido con las tres apps en carga de stage.

### Checklist de pre-migración (verificar antes de la primera importación)

Ningún `git filter-repo` se ejecuta hasta que esta tabla esté completa y verificada por el
owner. Verificación por repo origen (los cuatro), en el orden de importación propuesto:

| # | Verificación | Cómo se comprueba | Bloquea |
|---|---|---|---|
| M1 | Árbol de trabajo limpio y `main` sincronizada con `origin` | `git -C <repo> status --porcelain` vacío; `git pull --ff-only` sin cambios | Todos |
| M2 | Sin PRs abiertos ni merges pendientes en el repo origen | `gh pr list --repo <repo> --state open` vacío | Todos |
| M3 | Inventario de tags a preservar (`sdk-v*` de plataforma; tags de releases de cada app) | `git -C <repo> tag -l` | Todos |
| M4 | Secretos fuera del historial (escaneo completo, no sólo HEAD) | `gitleaks detect --source <repo>` (o `git log -p` con patrones); hallazgos ⇒ `git filter-repo --replace-text` antes de importar | Todos |
| M5 | `git-filter-repo` disponible y en versión soportada | `pip install git-filter-repo && git filter-repo --version` | Todos |
| M6 | Workflows de la app inventariados y plan de migración a `app-<x>.yml` con path filters anotado | revisión de `.github/workflows/` del repo origen | Apps |
| M7 | Copias vendoreadas del SDK migradas a paquete (fase intermedia cerrada) o plan de re-vendoreo post-importación | `docs/SDK_RELEASE_AND_DRIFT.md` §4/§6 | Apps |
| M8 | Issues y PRs abiertos cerrados o migrados; repo listo para archivar en modo lectura | `gh issue list --repo <repo> --state open` vacío | Todos |

Resultado de la auditoría automatizada (2026-12-29, PR #20; escaneo local de sólo lectura sobre
los 4 clones en `C:\projects`):

| # | nexolaboral-platform | convencion-aspire-ai | bp-laboral | avila-erp | Estado |
|---|---|---|---|---|---|
| M1 | ✅ limpio, main sincronizada | ✅ limpio; `main` 1 commit detrás (`#175`, gate integrado) | ✅ limpio; `main` 8 commits detrás (`#103` mergeado) | ✅ limpio; `main` 2 commits detrás (`#53` mergeado) | 🟡 `git pull --ff-only` pendiente en las 3 apps (sin cambios locales que impidan ff) |
| M2 | ✅ sin PRs abiertos | ✅ sin PRs abiertos | ✅ sin PRs abiertos | ✅ sin PRs abiertos | 🟢 |
| M3 | ✅ sin tags (primer `sdk-v1.0.0` pendiente de etiquetar) | ✅ sin tags | ✅ sin tags | ✅ sin tags | 🟢 inventario vacío y consistente |
| M4 | 🟡 gitleaks no instalado en la máquina; escaneo local no ejecutable. Mitigado: `secret-scan` (gitleaks-action@v2) añadido al CI de plataforma en PR #20; avila-erp ya usa gitleaks-action@v2, bp-laboral y convencion-aspire-ai tienen jobs propios de secret scan en CI | ídem (CI verde) | ídem (CI verde) | ídem (CI verde) | 🟡 escaneo de historial completo pendiente de CI verde |
| M5 | ❌ `git-filter-repo` no instalado en la máquina (ni pip disponible) | — | — | — | 🔴 instalar antes de la primera importación |
| M6 | 2 workflows (`ci.yml`, `sdk-release.yml`) | 7 workflows (backup, ci, deploy, infrastructure, ops-probe, staging-exercise, staging-smoke) | 3 workflows (backend-quality, do-droplet-test-deploy, frontend-browser) | 2 workflows (ci.yml, codeql.yml) | 🟢 inventario completo; plan `app-<x>.yml` pendiente por app |
| M7 | n/a (fuente del SDK) | ✅ paquete 1.0.0 (PR #176 mergeado 2026-12-30) | ✅ paquete 1.0.0 (PR #104 mergeado 2026-12-30) | ✅ paquete 1.0.0 (PR #54 mergeado 2026-12-30) | 🟢 **fase intermedia cerrada: las 3 apps consumen `NexoLaboral.Entitlements.Client 1.0.0` por `PackageReference`; cero copias vendoreadas en `main`** (evidencia: `docs/F0_22_RISKS_AND_LIMITATIONS.md`) |
| M8 | ✅ sin issues abiertos | ❌ 3 issues abiertos (#137, #52, #47) | ✅ sin issues abiertos | ✅ sin issues abiertos | 🟡 cerrar/migrar issues de convencion-aspire-ai antes de archivar |

**Actualización 2026-12-30:** M4 y M7 están 🟢; M5 pasa a 🟡 con la vía de contenedor efímero
ya probada (pendiente de decisión del owner); M8 sigue 🟡 con los issues #52 y #47 de
`convencion-aspire-ai` (#137 ya cerrado). El smoke real P1–P9 quedó cerrado; ver
`docs/F0_22_RISKS_AND_LIMITATIONS.md` §Smoke real P1–P9.

**Alternativa para M5 sin instalar nada en la máquina Windows (2026-12-29, PR #21):** el
bloqueo de M5 es sólo de entorno local; `git-filter-repo` no necesita instalarse en el host si
se ejecuta de cualquiera de estas formas equivalentes (eligiendo **una** y documentándola en el
PR de importación):

1. **Contenedor efímero (recomendada, vía ya probada):** `docker run --rm -v <repo>:/work -w /work
   ghcr.io/newren/git-filter-repo:latest --analyze` (y `--replace-text`/`--path` según el plan
   de importación). El contenedor monta un clon desechable, no deja rastro en la máquina y la
   versión queda fija por digest. Requiere Docker Desktop (ya presente: 29.10.2) y ejecutarlo
   **sólo** sobre un clon desechable, nunca sobre el clon de trabajo.
2. **Job efímero de CI:** un workflow `workflow_dispatch` en un repo desechable (o un job
   manual en este repo, gated a `environment: sdk-release`) que clona el repo origen, corre
   `pip install git-filter-repo` + el filtro y sube el resultado como artefacto. Ventaja: queda
   auditado en el run; inconveniente: el repo importado se descarga como artefacto, no como
   push directo.
3. **Host Fedora:** si la migración se ejecuta desde el host Linux en lugar de la máquina
   Windows, `sudo dnf install git-filter-repo` (paquete oficial de Fedora, versión mantenida) y
   se ejecuta allí sobre el clon desechable.

En cualquiera de las tres vías, la regla no cambia: **ningún `git filter-repo` se ejecuta hasta
que M1–M8 esté 100% verde** (hoy M4 está 🟢, M5 está 🟡 con la vía de contenedor efímero probada
y pendiente de la decisión del owner, y M8 está 🟡 por los issues #52/#47; M7 quedó 🟢 el
2026-12-30 con los PRs #176/#104/#54) y haya decisión explícita del owner con la tabla completa
delante. La ejecución en contenedor/CI es la alternativa documentada, no una autorización: el
bloqueo de la tabla M se mantiene hasta que el owner lo levante explícitamente.

Reglas durante la migración: un repo por vez en el orden propuesto, un PR de importación por

### Plan de un solo droplet (precondiciones extendidas P1–P9 + D1–D3)

Las precondiciones P1–P9 de `docs/F1_STAGE_SMOKE_EVIDENCE.md` §3 son la base (ese documento
conserva el borrador histórico; el estado vigente al 2026-12-30 está en
`docs/F0_22_RISKS_AND_LIMITATIONS.md` §Smoke real P1–P9); para coexistir con las tres apps se
extienden con requisitos de coexistencia:

| # | Precondición | Estado F1 | Requisito del droplet único |
|---|---|---|---|
| P1 | Acceso SSH al droplet desde la máquina del operador | ✅ `bplaboral-test` (143.198.75.45) accesible por SSH | Igual, más usuario no-root y Docker instalado |
| P2 | `deploy/.env` real (sin `REPLACE_WITH_*`, `PLATFORM_KNOWN_PROXIES`, `PLATFORM_ADMIN_ALLOWED_IPS`) | ✅ `deploy/.env` real (600), `validate-env.sh` en verde; `PLATFORM_KNOWN_PROXIES` configurado; Admin API por loopback interno | + variables de las 3 apps (tokens de servicio, `ServiceTokenFile`) |
| P3 | Stack de plataforma sano (postgres, migrator, api, dashboard, edge) | ✅ `platform-postgres` solo en red interna; `platform-migrator` ejecutado; api/dashboard healthy; `platform-edge` en 80/443; sin colisión con 5080/5432/8443 | + contenedores de las 3 apps en el mismo compose |
| P4 | Tenant/capability/entitlements provisionados (convenciones) | ✅ 3 tenants activos (`stage-pilot`: convenciones, bplaboral, avila); 8/8 capabilities; mapeos 1:1 | + tenants `avila` y `bplaboral` |
| P5 | Service tokens acuñados (convenciones) | ✅ 3 service tokens (modo 600, TTL 900 s) verificados 200 allowed por Caddy | + tokens de `avila` y `bplaboral` |
| P6 | Worker de Convenciones desplegado en stage | ✅ `deploy.yml` run 52804974093 success (2026-12-30) | + jobs de BP Laboral en el mismo droplet |
| P7 | Deploy/autenticación NuGet de las apps desplegables; Ávila sin Docker/deploy documentado | ✅ deploy de bp-laboral (run 52805659748) y de convencion (run 52804974093) en success; Ávila CI/CodeQL verdes con 1.0.0 | + imágenes de BP Laboral y Convenciones, por SHA desde CI |
| P8 | Provisionamiento de Ávila (tenant, capability, token) | ✅ tenant avila activo, 6 capabilities y service token; sin deploy de la app | + capabilities de BP Laboral |
| P9 | Ventana coordinada para kill switch global `*` | ✅ drill `p9drill`: 8/8 allowed → 8/8 `kill_switch_active` → 8/8 allowed; 2 eventos auditados | + kill switch probado contra las 3 apps |
| D1 | Recursos por servicio (`mem_limit`/`cpus`) y alertas de disco/memoria | — | Nuevo: un worker de una app no puede dejar sin memoria a la plataforma |
| D2 | Backups y restauración probada por base/app | — | Nuevo: restauración independiente por app |
| D3 | Rollback por servicio con el SHA anterior sin redeploy del resto | — | Nuevo: ensayado en stage antes de producción |

Estado al 2026-12-30: P1–P9 cerrados; evidencia en
`docs/F0_22_RISKS_AND_LIMITATIONS.md` §Smoke real P1–P9.

Criterio de entrada del droplet único: fase intermedia cerrada (las tres apps consumiendo el
paquete SDK), P1–P9 resueltos (smoke real 2026-12-30; Ávila sin Docker/deploy documentada) y
D1–D3 ensayados en stage con las tres apps en carga.

---

## Resumen de secuencia

```text
F1 (hoy)          4 repos  · SDK como paquete 1.0.0 ×3 (fase intermedia cerrada 2026-12-30)
                  · 1 droplet de plataforma · apps en su despliegue
Intermedia        4 repos  · SDK como paquete SemVer · drift vigilado por workflow
Futura            1 repo   · path filters + CODEOWNERS · 1 compose para todo el droplet
```

Cada transición es reversible hasta archivar los repos originales; esa acción final requiere
decisión explícita del owner y queda fuera de este documento.
