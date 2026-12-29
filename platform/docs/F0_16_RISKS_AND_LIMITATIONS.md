# F0.16 — Riesgos y limitaciones (preflight de release SDK y pre-migración a monorepo)

Estado: rama `chore/sdk-release-dry-run-and-monorepo-preflight`, PR hacia `main` en el repositorio
exacto `acamposve/nexolaboral-platform`, creada desde `main` en `bb6f8b8` (merge del PR #18). No
modifica `avila-erp`, `bp-laboral` ni `convencion-aspire-ai`; no ejecuta `git filter-repo`; respeta
`CONSTITUTION.md`, ADR-001..ADR-004 y `docs/DB_ROLES.md` (PostgreSQL único sin Supabase, tenant
resuelto por servidor, fail-closed, cero tablas compartidas o FKs entre apps).

## Qué se implementó

| Área | Implementación | Verificación |
|---|---|---|
| Preflight de release SDK | `docs/SDK_RELEASE_AND_DRIFT.md` §7: creación del environment `sdk-release` (Settings → Environments, required reviewer owner, `packages: write` del `GITHUB_TOKEN`), ensayo `workflow_dispatch` con `dry_run: true` (criterios de salida por job), validación de artefactos `.nupkg`/`.tgz` (metadatos, allowlist `files`, instalación de humo opcional) y etiquetado `sdk-v1.0.0` con rollback del tag si falla | Revisión documental; el ensayo real lo ejecuta el owner (requiere GitHub UI) |
| Checklist de pre-migración | `docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md`: tabla M1–M8 (árbol limpio, PRs abiertos, tags a preservar, secretos fuera del historial con `gitleaks`, `git-filter-repo` disponible, workflows a migrar, vendoreo, issues) con reglas durante la migración | Revisión documental |
| Plan de un solo droplet | Tabla P1–P9 (estado F1) extendida con D1–D3 (recursos por servicio, backups por app, rollback por servicio) y criterio de entrada | Revisión documental |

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
- `sh scripts/check-sdk-drift.sh`: OK (1.0.0/1.0.0) + test negativo verificado (exit 1).
- Dashboard: build + Vitest 10/10.
- SDK TypeScript: `tsc --noEmit` + Vitest 10/10.
- `bash deploy/stage-f1/validate-env.sh --self-test`: 32/32 fixtures.
- `verify-admin-allowlist.sh`: verificado por el job `compose-config` de CI (ejecución local
  bloqueada por política del entorno sobre docker.sock; ya verde en PRs #14/#15/#17/#18).

## Pendientes y riesgos aceptados

1. **El ensayo `dry_run` del workflow `sdk-release.yml` no se ha ejecutado todavía.** Requiere
   que el owner cree el environment `sdk-release` en la UI de GitHub (no automatizable desde
   aquí) y dispare el `workflow_dispatch`; los criterios de salida están en
   `docs/SDK_RELEASE_AND_DRIFT.md` §7.2.
2. **Permisos de `GITHUB_TOKEN` sin verificar en vivo.** El preflight documenta verificar
   "Read and write packages"; si el repo usa permisos de solo-lectura por defecto, el primer
   intento de publicación fallará (fail-closed) y requerirá ajuste en Settings o
   `permissions: packages: write` en el workflow.
3. **Smoke de stage sigue sin ejecutarse** (P1–P9 sin cambios; sin acceso al droplet).
4. **Migración a monorepo no comienza**: el checklist M1–M8 es precondición, no ejecución; el
   primer `git filter-repo` requiere decisión explícita del owner con la tabla completa.
5. **Riesgos heredados sin cambios.** Tokens puente de vida corta, rate limiting en memoria,
   `platform.tenants` global sin RLS, drift de copias vendoreadas verificado manualmente y demás
   pendientes siguen documentados en F0.3/F0.11/F0.12/F0.13/F0.14/F0.15.
