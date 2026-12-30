# F0.22 — Riesgos y limitaciones (M7 cerrado; fase intermedia del SDK)

Estado: rama `docs/m7-closed-and-f1-readiness`, PR hacia `main` en el repositorio exacto
`acamposve/nexolaboral-platform`, creada desde `main` en `0473a2c` (merge del PR #24). No
modifica `avila-erp`, `bp-laboral` ni `convencion-aspire-ai`; no ejecuta `git filter-repo`;
respeta `CONSTITUTION.md`, ADR-001..ADR-004 y `docs/DB_ROLES.md` (PostgreSQL único sin Supabase,
tenant resuelto por servidor, fail-closed, cero tablas compartidas o FKs entre apps).

## Qué se implementó

| Área | Implementación | Verificación |
|---|---|---|
| Cierre formal de M7 | Las tres apps consumen `NexoLaboral.Entitlements.Client 1.0.0` por `PackageReference`; cero copias vendoreadas en `main` de las 3 apps | `gh pr view` (3× MERGED) + árbol `git/trees` de `main` por app (0 resultados para `EntitlementsClient.cs`) |
| Tabla M1–M8 actualizada | `docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md`: M7 → 🟢 con evidencia de los 3 PRs | Revisión documental |
| Requisito BuildKit secret | Recordado en roadmap y en este doc: los `Dockerfile` de las apps que publiquen el Worker/API necesitan el token `read:packages` como BuildKit secret para stage | Revisión documental |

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
| M4 | 🟡 gitleaks en CI (PR #20); escaneo de historial completo pendiente de ejecución local/CI | ídem (CI verde) | ídem (CI verde) | ídem (CI verde) | 🟡 escaneo de historial completo pendiente |
| M5 | ❌ `git-filter-repo` no instalado en la máquina (ni pip disponible) | — | — | — | 🔴 alternativas sin instalación local documentadas (contenedor/CI/host Fedora) |
| M6 | 2 workflows (`ci.yml`, `sdk-release.yml`) | 7 workflows | 3 workflows | 3 workflows (ci.yml, codeql.yml + CodeQL autenticado) | 🟢 inventario completo; plan `app-<x>.yml` pendiente por app |
| M7 | n/a (fuente del SDK) | ✅ paquete 1.0.0 (PR #176) | ✅ paquete 1.0.0 (PR #104) | ✅ paquete 1.0.0 (PR #54) | 🟢 **fase intermedia cerrada: las 3 apps consumen el paquete** |
| M8 | ✅ sin issues abiertos | ❌ 3 issues abiertos (#137, #52, #47) | ✅ sin issues abiertos | ✅ sin issues abiertos | 🟡 cerrar/migrar issues de convencion-aspire-ai antes de archivar |

## Requisito BuildKit secret para stage (recordatorio)

Los `Dockerfile` de las apps que construyen el consumidor del SDK (Worker de Convenciones, API
de BP Laboral, API de Ávila) ejecutan `dotnet restore` dentro del build Docker. Con el paquete
en GitHub Packages, ese restore necesita un token con `read:packages`:

- **CI de las apps:** resuelto — `GITHUB_TOKEN` con `packages: read` vía `setup-dotnet`
  `source-url` (los 3 PRs de M7).
- **Builds Docker (deploy de las apps):** pendiente por app — pasar el token como **BuildKit
  secret** (`docker build --secret id=nuget_token,src=...` + `RUN --mount=type=secret` en el
  Dockerfile) o montar un `nuget.config` de usuario en la imagen builder. Sin esto, el primer
  `docker build` de stage fallará con 401 contra `nuget.pkg.github.com`. No commitear tokens ni
  usar `ARG` con el token (queda en el historial/capas).

## Pendientes y riesgos aceptados

1. **Smoke real en el droplet sigue sin ejecutarse** (P1–P9 sin cambios; sin acceso al droplet
   desde esta máquina). Detalle en el roadmap §Plan de un solo droplet.
2. **Migración a monorepo no comienza**: M5 sigue en rojo (alternativas documentadas en el
   roadmap); M4/M8 en amarillo; el primer `git filter-repo` requiere M1–M8 100% verde y
   decisión explícita del owner.
3. **BuildKit secret pendiente por app** para los builds Docker de stage (ver sección arriba).
4. **Riesgos heredados sin cambios.** Tokens puente de vida corta, rate limiting en memoria,
   `platform.tenants` global sin RLS y demás pendientes siguen documentados en
   F0.3/F0.11/F0.12/F0.13/F0.14/F0.15/F0.16/F0.18/F0.19.
