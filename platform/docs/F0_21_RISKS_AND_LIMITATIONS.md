# F0.21 — Riesgos y limitaciones (release `sdk-v1.0.0` publicado; cierre de M7)

Estado: rama `docs/sdk-v1-0-0-published`, PR hacia `main` en el repositorio exacto
`acamposve/nexolaboral-platform`, creada desde `main` en `d577c40` (merge del PR #23). No
modifica `avila-erp`, `bp-laboral` ni `convencion-aspire-ai`; no ejecuta `git filter-repo`;
respeta `CONSTITUTION.md`, ADR-001..ADR-004 y `docs/DB_ROLES.md` (PostgreSQL único sin Supabase,
tenant resuelto por servidor, fail-closed, cero tablas compartidas o FKs entre apps).

## Qué se implementó

| Área | Implementación | Verificación |
|---|---|---|
| Registro del release publicado | `docs/SDK_RELEASE_AND_DRIFT.md` §6: estado **PUBLISHED** con evidencia (run 52583843871, assets del release, logs de publish) | `gh release view`, `gh run view --log`, `gh api` |
| Plan de cierre de M7 | `docs/F0_21_RISKS_AND_LIMITATIONS.md`: plan inmediato por app para reemplazar copias vendoreadas por `PackageReference` `1.0.0` | Revisión documental |

## Estado del release `sdk-v1.0.0`

| Paquete | Registro | Estado | Evidencia |
|---|---|---|---|
| `NexoLaboral.Entitlements.Client` | GitHub Packages (NuGet) de `acamposve` | ✅ publicado (1.0.0) | run 52571949586 (primer intento) + `--skip-duplicate` no-op en 52583843871 |
| `@acamposve/entitlements-client` | GitHub Packages (npm) | ✅ publicado (1.0.0) | run 52583843871, log `+ @acamposve/entitlements-client@1.0.0` |
| GitHub release | `sdk-v1.0.0` | ✅ publicada | assets `.nupkg` + `.tgz` adjuntos, creada por `github-actions[bot]` |

## Plan inmediato para cerrar M7 (reemplazo de copias vendoreadas)

Objetivo: que cada app referencie `NexoLaboral.Entitlements.Client 1.0.0` (NuGet) en lugar de
su copia vendoreada. Orden propuesto (menor riesgo primero: la app con el gate más reciente y
tests de gate ya alineados al contrato actual):

1. **`convencion-aspire-ai`** (primero): PR en su repo que
   - agrega `nuget.config` con el feed `https://nuget.pkg.github.com/acamposve/index.json` (si
     no existe) y autenticación para CI (`GITHUB_TOKEN` con `packages: read`),
   - reemplaza la copia vendoreada `EntitlementsClient.cs` @ `c0cd888` por
     `<PackageReference Include="NexoLaboral.Entitlements.Client" Version="1.0.0" />`
     (versión exacta, sin rangos flotantes),
   - ajusta `using`/namespace y conserva los tests de gate (`PlatformEntitlementsGateTests`,
     `WorkerGateStubs`) ahora contra el paquete,
   - verifica CI verde (build + tests de gate).
2. **`bp-laboral`** (segundo): mismo patrón; su PR #103 ya integró RLS + gate, así que el
   cambio es simétrico al de convencion-aspire-ai.
3. **`avila-erp`** (tercero): mismo patrón sobre sus command guards; su PR #53 ya verificó la
   resolución DI del guard.

Reglas transversales (sin cambios desde F0.19):

- Un PR por repo, **en el repo de la app**; este repo no toca código de las apps.
- Versión **fijada** `1.0.0` (sin rangos flotantes); Dependabot/Renovate sólo para el paquete
  del SDK.
- Autenticación de GitHub Packages en CI/Docker builds de cada app: token de lectura
  (`packages: read`) — riesgo documentado en el roadmap; se resuelve por app con
  `GITHUB_TOKEN` en CI y `ServiceTokenFile`/PAT en builds Docker locales.
- Tras las tres migraciones: cerrar la fase intermedia (criterios en
  `docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md` §Fase intermedia) y re-evaluar M7.

## Pendientes y riesgos aceptados

1. **M7 cerrado el 2026-12-30 (🟢).** Los 3 PRs de consumo se mergeearon en el orden previsto:
   `convencion-aspire-ai` #176, `bp-laboral` #104 y `avila-erp` #54. Evidencia y estado
   actualizado en `docs/F0_22_RISKS_AND_LIMITATIONS.md`. Este documento conserva el plan tal
   como se registró antes de ejecutarlo.
2. **Autenticación de GitHub Packages en las apps** (heredado): los builds de CI de las apps
   necesitan token con `packages: read` sobre el feed de `acamposve`; si algún build Docker
   consume el paquete, requiere el token dentro del build (BuildKit secret o similar).
3. **Smoke real en el droplet sigue sin ejecutarse** (P1–P9 sin cambios; sin acceso al droplet
   desde esta máquina).
4. **Migración a monorepo no comienza**: M5 sigue en rojo (alternativas documentadas en el
   roadmap); M4/M8 en amarillo; el primer `git filter-repo` requiere M1–M8 100% verde y
   decisión explícita del owner.
5. **Riesgos heredados sin cambios.** Tokens puente de vida corta, rate limiting en memoria,
   `platform.tenants` global sin RLS y demás pendientes siguen documentados en
   F0.3/F0.11/F0.12/F0.13/F0.14/F0.15/F0.16/F0.18/F0.19.
