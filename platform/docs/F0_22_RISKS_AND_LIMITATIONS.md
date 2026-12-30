# F0.22 — Riesgos y limitaciones (M7 cerrado; smoke real P1–P9 cerrado)

Estado: rama `docs/p1-p9-stage-smoke-closed`, PR hacia `main` en el repositorio exacto
`acamposve/nexolaboral-platform`, creada desde `main` en `d16664e` (merge del PR #27). No
modifica `avila-erp`, `bp-laboral` ni `convencion-aspire-ai`; no ejecuta `git filter-repo`;
respeta `CONSTITUTION.md`, ADR-001..ADR-004 y `docs/DB_ROLES.md` (PostgreSQL único sin Supabase,
tenant resuelto por servidor, fail-closed, cero tablas compartidas o FKs entre apps).

## Qué se implementó

| Área | Implementación | Verificación |
|---|---|---|
| Cierre formal de M7 | Las tres apps consumen `NexoLaboral.Entitlements.Client 1.0.0` por `PackageReference`; cero copias vendoreadas en `main` de las 3 apps | `gh pr view` (3× MERGED) + árbol `git/trees` de `main` por app (0 resultados para `EntitlementsClient.cs`) |
| Tabla M1–M8 actualizada | `docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md`: M7 → 🟢 con evidencia de los 3 PRs | Revisión documental |
| Requisito BuildKit secret | Recordado en roadmap y en este doc: los `Dockerfile` de las apps que publiquen el Worker/API necesitan el token `read:packages` como BuildKit secret para stage | Revisión documental |
| Cierre del smoke real P1–P9 | Evidencia del droplet `bplaboral-test` (143.198.75.45), stack, 3 tenants / 8 capabilities / 3 service tokens, deploys de Convenciones y BP Laboral, drill `p9drill` y estado de Ávila sin Docker/deploy | `gh run view`, `gh issue list`, verificación en el droplet y revisión documental |

## Evidencia del cierre de M7 (2026-12-30)

| App | PR | Estado | Migración |
|---|---|---|---|
| `convencion-aspire-ai` | [#176](https://github.com/acamposve/convencion-aspire-ai/pull/176) | MERGED 2026-12-30T10:23:26Z | `nuget.config` + `PackageReference 1.0.0` (CPM) + CI `packages: read`; vendoreado eliminado |
| `bp-laboral` | [#104](https://github.com/acamposve/bp-laboral/pull/104) | MERGED 2026-12-30T11:07:13Z | `nuget.config` + `PackageReference 1.0.0` (CPM) + lock files regenerados en CI + CI auth; vendoreado eliminado |
| `avila-erp` | [#54](https://github.com/acamposve/avila-erp/pull/54) | MERGED 2026-12-30T11:32:32Z | `nuget.config` + `PackageReference 1.0.0` (sin CPM) + CI/CodeQL auth; vendoreado eliminado |

Verificación de cero vendoreado: `gh api repos/<app>/git/trees/main?recursive=1` filtrado por
`EntitlementsClient` devuelve 0 resultados en las tres apps (el índice de code search puede
mostrar resultados obsoletos; el árbol de `main` es la fuente de verdad).

## Estado M1–M8 tras el cierre de M7

| # | nexolaboral-platform | convencion-aspire-ai | bp-laboral | avila-erp | Estado |
|---|---|---|---|---|---|
| M1 | ✅ limpio, main sincronizada | ✅ limpio, main sincronizada (post #176) | ✅ limpio, main sincronizada (post #104) | ✅ limpio, main sincronizada (post #54) | 🟢 |
| M2 | ✅ sin PRs abiertos | ✅ sin PRs abiertos | ✅ sin PRs abiertos | ✅ sin PRs abiertos | 🟢 |
| M3 | ✅ tag `sdk-v1.0.0` | ✅ sin tags | ✅ sin tags | ✅ sin tags | 🟢 |
| M4 | 🟢 escaneo gitleaks de historial completo ejecutado 2026-12-30 (contenedor efímero `ghcr.io/gitleaks/gitleaks:latest`, `--redact`): 46 commits, 2 hallazgos, ambos falsos positivos (placeholder `Idempotency-Key` en README y `OPERATOR_SECRET=integration-*` en script de integración); gitleaks en CI desde PR #20 | ídem (CI verde) | ídem (CI verde) | ídem (CI verde) | 🟢 escaneo de historial completo ejecutado en los 4 repos |
| M5 | ❌ `git-filter-repo` no instalado en el host; vía de contenedor efímero ya probada | — | — | — | 🟡 herramienta disponible por contenedor; falta decisión del owner para iniciar la importación |
| M6 | 2 workflows (`ci.yml`, `sdk-release.yml`) | 7 workflows | 3 workflows | 3 workflows (ci.yml, codeql.yml + CodeQL autenticado) | 🟢 inventario completo; plan `app-<x>.yml` pendiente por app |
| M7 | n/a (fuente del SDK) | ✅ paquete 1.0.0 (PR #176) | ✅ paquete 1.0.0 (PR #104) | ✅ paquete 1.0.0 (PR #54) | 🟢 **fase intermedia cerrada: las 3 apps consumen el paquete** |
| M8 | ✅ sin issues abiertos | ❌ 2 issues abiertos (#52, #47) | ✅ sin issues abiertos | ✅ sin issues abiertos | 🟡 cerrar/migrar issues de convencion-aspire-ai antes de archivar |

## Smoke real P1–P9 en el droplet de stage (2026-12-30)

Ejecutado en `bplaboral-test` (`143.198.75.45`), usuario `deploy`, con el stack en
`/opt/nexolaboral` (`deploy/compose.stage.yml`). No se transcriben tokens, secretos ni valores
de `deploy/.env`.

### Droplet y stack (P1–P3)

| Evidencia | Resultado |
|---|---|
| Host | `bplaboral-test` (`143.198.75.45`) accesible por SSH; swap `/swapfile` de 2 GB activo y en `/etc/fstab` |
| Stack | `/opt/nexolaboral`; `platform-postgres` sin puerto en el host (solo red interna de Docker); `platform-migrator` ejecutado (one-shot); `platform-api` y `platform-dashboard` healthy; `platform-edge` en `80/443` |
| Puertos | Sin colisión con `bplaboral-web` (`127.0.0.1:5080`), `postgresql@18-main` (`127.0.0.1:5432`) ni `nginx` (`0.0.0.0:8443`) |
| Configuración | `deploy/.env` real (modo 600) y `deploy/stage-f1/validate-env.sh deploy/.env` en verde; `PLATFORM_KNOWN_PROXIES` configurado. La Admin API se ejercitó por loopback interno al contenedor `platform-api` |

### Tenants, capabilities y service tokens (P4/P5/P8)

| Evidencia | Resultado |
|---|---|
| Tenants | 3 tenants activos con plan `stage-pilot` (`Convenciones`, `BP Laboral`, `Avila`) y mapeo 1:1 activo a su app |
| Capabilities | 8/8 habilitadas: `convenciones.worker.process` (Convenciones); `bplaboral.sales.invoice.issue` (BP Laboral); `avila.sales.command`, `avila.purchasing.command`, `avila.inventory.command`, `avila.billing.command`, `avila.accounting.command` y `avila.outbox.dispatch` (Avila) |
| Service tokens | 3 tokens en `/opt/nexolaboral/secrets/`, modo `600` y TTL 900 s; evaluate por Caddy: 200 allowed 1/1 (Convenciones), 1/1 (BP Laboral) y 6/6 (Avila) |
| Verificación Admin API | `GET /v1/admin/tenants` y features por tenant: tenants `active`; features 1/1, 1/1 y 6/6 permitidas |

### Deploys de apps (P6/P7)

| App | Evidencia |
|---|---|
| `convencion-aspire-ai` | `Deploy staging` (`deploy.yml`) en `success` tras el merge del PR #179 ([run 52804974093](https://github.com/acamposve/convencion-aspire-ai/actions/runs/52804974093), 2026-12-30T17:41Z, head `4bec6b0`) |
| `bp-laboral` | `DO Droplet test deployment` (`do-droplet-test-deploy.yml`) en `success` ([run 52805659748](https://github.com/acamposve/bp-laboral/actions/runs/52805659748), 2026-12-30T17:45Z, head `048bce8`) |
| `avila-erp` | Sin `Dockerfile` ni deploy workflow; CI y CodeQL en verde con `NexoLaboral.Entitlements.Client 1.0.0` ([CI 52747575526](https://github.com/acamposve/avila-erp/actions/runs/52747575526), [CodeQL 52747575505](https://github.com/acamposve/avila-erp/actions/runs/52747575505), 2026-12-30T12:13Z; PRs #54/#55). Se documenta como limitación de alcance: no hay imagen de Ávila que desplegar |

### Kill switch global `*` (P9)

Drill con correlationId `p9drill` ejecutado el 2026-12-30:

| Fase | HTTP | Resultado |
|---|---|---|
| Baseline | 200 por tenant | 8/8 allowed (`reason=allowed`, `source=effective`) |
| Activación de `*` | 200 | 8/8 denegadas (`allowed=false`, `reason=kill_switch_active`, `source=kill_switch`) |
| Desactivación y restauración | 200 por tenant | 8/8 allowed otra vez |
| Auditoría | 200 | 2 eventos `global_kill_switch.upserted` con correlationId `p9drill` (uno `enabled=true`, otro `enabled=false`); estado final `*` = `enabled=false` |

Las evaluaciones se hicieron a través de Caddy (`http://127.0.0.1:80`). Sin tokens, secretos ni
valores de `.env` en esta evidencia.

## Autenticación NuGet en deploy/build — P7 validado (2026-12-30)

El requisito de autenticación para los restores fuera de CI quedó cubierto en las tres apps
(PRs #177/#105/#55 mergeados el 2026-12-30). El mecanismo real difiere por app porque no todas
usan Docker:

| App | Mecanismo real | PR | Validación en vivo |
|---|---|---|---|
| `convencion-aspire-ai` | **BuildKit secret**: el `Dockerfile` monta `--mount=type=secret,id=nuget_token`, genera un `nuget.config` autenticado desechable y lo borra en el mismo `RUN` (nunca `ARG`/`COPY`); `deploy.yml` pasa `GITHUB_TOKEN` como `NUGET_TOKEN` | [#177](https://github.com/acamposve/convencion-aspire-ai/pull/177) + [#179](https://github.com/acamposve/convencion-aspire-ai/pull/179) MERGED | ✅ `Deploy staging` run 52804974093 (2026-12-30T17:41Z) success |
| `bp-laboral` | **Sin Docker** — el deploy restaura en el runner: `setup-dotnet` `source-url` + `NUGET_AUTH_TOKEN` y `packages: read` en `do-droplet-test-deploy.yml` | [#105](https://github.com/acamposve/bp-laboral/pull/105) MERGED | ✅ `DO Droplet test deployment` run 52805659748 (2026-12-30T17:45Z) success |
| `avila-erp` | **Sin Docker ni deploy workflow** — las únicas rutas de restore (CI `build-and-test`/`security` y CodeQL Autobuild) ya autenticaban desde #54; #55 documentó el mecanismo real | [#55](https://github.com/acamposve/avila-erp/pull/55) MERGED | Nada pendiente (no hay deploy que validar); CI y CodeQL verdes con 1.0.0 (runs 52747575526/52747575505) |

La validación real quedó cerrada con los runs exitosos de `deploy.yml` en convencion-aspire-ai
y `do-droplet-test-deploy.yml` en bp-laboral (ver sección P6/P7). Ávila no tiene deploy que
validar; CI y CodeQL siguen en verde con el paquete 1.0.0. Sin el secret/credencial el build o
restore falla rápido con 401 contra `nuget.pkg.github.com` (por diseño, sin fallback
silencioso). Nunca commitear tokens ni usar `ARG` con el token (queda en el historial/capas).

## Escaneo gitleaks de historial completo (M4, 2026-12-30)

Ejecutado con el contenedor efímero `ghcr.io/gitleaks/gitleaks:latest`
(`gitleaks detect --source <repo> --report-format json --redact`) sobre el historial completo de
los 4 repos clonados en la máquina. Sin valores de secretos en este documento (solo archivo,
commit, regla y veredicto):

| Repo | Commits | Hallazgos | Detalle (regla / archivo / commit) | Veredicto |
|---|---|---|---|---|
| `nexolaboral-platform` | 46 | 2 | `generic-api-key` / `README.md` @ `abd1e5c` (placeholder `Idempotency-Key` UUID de ejemplo en curl) · `generic-api-key` / `scripts/test-integration.sh` @ `c143043` (`OPERATOR_SECRET=integration-*`, credenciales sintéticas del entorno de integración) | **Falsos positivos** — placeholders de ejemplo/entorno de integración, no secretos reales |
| `convencion-aspire-ai` | 191 | 1 | `generic-api-key` / `tests/Convenciones.IntegrationTests/AuthorizationTests.cs` @ `247e0e6` (clave de test descriptiva pasada como `signingKey` en un test de autorización; literal omitido a propósito para no disparar el scanner de CI) | **Falso positivo** — clave de test, no un secreto |
| `bp-laboral` | 132 | 0 | — | **Limpio** |
| `avila-erp` | 116 | 0 | — | **Limpio** |

Conclusión M4: **sin secretos reales en el historial de los 4 repos**. Los 3 hallazgos son
falsos positivos verificables (placeholders de ejemplo, credenciales sintéticas de integración y
una clave de test descriptiva). Los reportes JSON completos (con `--redact`, sin valores) no se
commitean; se conservan localmente en `.coda/tmp/m4/` (fuera del control de versiones).

## Pendientes y riesgos aceptados

1. **P1–P9 cerrados el 2026-12-30.** El smoke real quedó ejecutado en `bplaboral-test`
   (`143.198.75.45`), con la limitación de alcance de `avila-erp` sin Docker/deploy documentada
   en la sección anterior.
2. **Migración a monorepo no comienza**: M5 tiene ya la vía de contenedor efímero probada y
   sigue pendiente de la decisión del owner; M8 sigue 🟡 por los issues #52 y #47 de
   `convencion-aspire-ai`; el primer `git filter-repo` requiere M1–M8 100% verde y decisión
   explícita del owner. M4 quedó 🟢 el 2026-12-30 con el escaneo de historial completo
   (ver sección arriba).
3. **Riesgos heredados sin cambios.** Tokens puente de vida corta, rate limiting en memoria,
   `platform.tenants` global sin RLS y demás pendientes siguen documentados en
   F0.3/F0.11/F0.12/F0.13/F0.14/F0.15/F0.16/F0.18/F0.19.
