# F0.15 — Riesgos y limitaciones (release SDK y RFC de convergencia)

Estado: rama `feat/sdk-release-workflow-and-monorepo-rfc`, PR hacia `main` en el repositorio
exacto `acamposve/nexolaboral-platform`, creada desde `main` en `ee79699` (merge del PR #17). No
modifica `avila-erp`, `bp-laboral` ni `convencion-aspire-ai`; respeta `CONSTITUTION.md`,
ADR-001..ADR-004 y `docs/DB_ROLES.md` (PostgreSQL único sin Supabase, tenant resuelto por
servidor, fail-closed, cero tablas compartidas o FKs entre apps).

## Qué se implementó

| Área | Implementación | Verificación |
|---|---|---|
| Workflow de release SDK | `.github/workflows/sdk-release.yml`: disparado por tags `sdk-v*` y `workflow_dispatch` (con `dry_run` por defecto). Job `validate` (drift check + tag vs versión csproj/package.json), `pack-dotnet` (build+test Release `-warnaserror`, `dotnet pack` determinista), `pack-typescript` (`npm ci`, `tsc --noEmit`, vitest, `npm pack`), job `release` que adjunta artefactos al GitHub Release | YAML validado con js-yaml; ejecución real pendiente del primer tag |
| Publicación controlada | La publicación a GitHub Packages y la creación del release requieren el **environment `sdk-release`** (aprobación manual del owner); un tag pusheado nunca publica solo. `workflow_dispatch` con `dry_run: true` (default) construye y empaqueta sin publicar. Artefactos (nupkg + tgz) siempre disponibles en el run | Revisión del workflow |
| RFC de convergencia | `docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md`: layout exacto (`platform/api|dashboard|db|docs`, `packages/sdk-dotnet|sdk-ts`, `apps/convenciones|bp-laboral|avila-erp`, `infra/compose`), orden de importación con `git filter-repo --to-subdirectory-filter` (bp-laboral → avila-erp → convencion-aspire-ai → plataforma como anfitrión), pasos repetibles por repo, CODEOWNERS propuesto y detalle de CI con path filters | Revisión documental |
| Cierre de deuda F0.13 | Riesgo 3 (test de DI del guard) marcado **RESUELTO** en `docs/F1_STAGE_SMOKE_EVIDENCE.md` §7: [avila-erp PR #53](https://github.com/acamposve/avila-erp/pull/53) con 3 pruebas DI (Enabled=true ⇒ `PlatformCommandEntitlementGuard` fail-closed; Enabled=false y sin config ⇒ `DisabledCommandEntitlementGuard`), CI+CodeQL verdes | Referencia al PR; tests en el repo de la app |

## Matriz local (misma que CI, HEAD final de la rama)

Entorno: Windows 11, .NET SDK 10.0.405, Node 26.15.0, Docker 29.10.2.

- `dotnet build NexoLaboral.slnx -c Release -warnaserror`: 0 warnings, 0 errores.
- `dotnet format NexoLaboral.slnx --verify-no-changes`: sin cambios.
- Unit tests plataforma: 37/37.
- SDK .NET: 16/16; `dotnet pack -c Release` genera `NexoLaboral.Entitlements.Client.1.0.0.nupkg`.
- Integration tests PostgreSQL 18: 29/29.
- OpenAPI (Redocly): válida (2 warnings cosméticos preexistentes).
- `docker compose -f deploy/compose.stage.yml config --quiet`: válido.
- `caddy validate` (`caddy:2.8.4-alpine`): `Valid configuration`.
- `sh scripts/check-sdk-drift.sh`: OK (1.0.0/1.0.0).
- Dashboard: build + Vitest 10/10.
- SDK TypeScript: `tsc --noEmit` + Vitest 10/10.
- `bash deploy/stage-f1/validate-env.sh --self-test`: 32/32 fixtures.
- `verify-admin-allowlist.sh`: verificado por el job `compose-config` de CI (ejecución local
  bloqueada por política del entorno sobre docker.sock; ya verde en PRs #14/#15/#17).

## Pendientes y riesgos aceptados

1. **Ningún tag `sdk-v*` creado todavía.** El workflow `sdk-release.yml` queda listo pero no se
   ha ejecutado; el primer release (`sdk-v1.0.0`) requiere: crear el environment `sdk-release`
   con revisión requerida del owner en Settings → Environments, y crear el tag tras mergear este
   PR. Sin aprobación, la publicación queda en espera (los artefactos siguen disponibles en el
   run).
2. **Publicación no probada end-to-end.** El workflow se valida por YAML y por analogía con los
   jobs de CI existentes; la primera corrida real (tag `sdk-v1.0.0`) puede requerir ajustes
   (permisos `packages: write` del `GITHUB_TOKEN`, visibilidad del paquete, `npm publish` del
   tarball contra el registry de GitHub Packages).
3. **Environment `sdk-release` no existe todavía** en el repo; debe crearse con "Required
   reviewers: owner" antes del primer tag, o la publicación fallará por falta de aprobación
   (comportamiento fail-closed deseado).
4. **Smoke de stage sigue sin ejecutarse** (P1–P9 de `docs/F1_STAGE_SMOKE_EVIDENCE.md` §3 sin
   cambios; el riesgo 3 de F0.13 quedó resuelto por avila-erp PR #53, pero el smoke en vivo
   sigue pendiente de entorno).
5. **RFC de convergencia sin ejecutar.** El roadmap ahora fija layout, orden de importación
   (`git filter-repo`), CODEOWNERS y path filters, pero la migración de repos no comienza hasta
   cerrar la fase intermedia (las tres apps consumiendo el paquete SDK).
6. **Riesgos heredados sin cambios.** Drift de copias vendoreadas verificado manualmente hasta
   migrar a paquetes (F0.14 riesgo 3), tokens puente de vida corta, rate limiting en memoria,
   `platform.tenants` global sin RLS y demás pendientes siguen documentados en
   F0.3/F0.11/F0.12/F0.13/F0.14.
