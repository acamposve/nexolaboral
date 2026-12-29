# F0.14 — Riesgos y limitaciones (empaquetado del SDK y control de drift)

Estado: rama `feat/sdk-packages-and-drift-check`, PR hacia `main` en el repositorio exacto
`acamposve/nexolaboral-platform`, creada desde `main` en `af6e17b` (merge del PR #16). No modifica
`avila-erp`, `bp-laboral` ni `convencion-aspire-ai`; respeta `CONSTITUTION.md`, ADR-001..ADR-004 y
`docs/DB_ROLES.md` (PostgreSQL único sin Supabase, tenant resuelto por servidor, fail-closed, cero
tablas compartidas o FKs entre apps).

## Qué se implementó

| Área | Implementación | Verificación |
|---|---|---|
| Empaquetado SDK .NET | `sdk/dotnet/NexoLaboral.Entitlements.Client.csproj` con `IsPackable=true`, metadatos NuGet completos, `Version=1.0.0`, build determinista + SourceLink (`ContinuousIntegrationBuild` en CI, `Deterministic`, `PublishRepositoryUrl`), README incluido en el paquete | `dotnet pack -c Release` genera `NexoLaboral.Entitlements.Client.1.0.0.nupkg` |
| SDK TypeScript | `sdk/typescript/package.json` con `version=1.0.0`, `files`, `publishConfig` (GitHub Packages npm), `repository`, `license` | `npm ci`, `tsc --noEmit`, Vitest 10/10 |
| Chequeo de drift | `scripts/check-sdk-drift.sh` + `scripts/sdk-drift-manifest.txt`: SHA-256 de las 4 fuentes del contrato, verificación de alineación de versiones .NET/TS, modo `--update` para el PR de release | Script OK (versión 1.0.0); test negativo: cambio en el SDK sin manifiesto ⇒ exit 1 con diff |
| CI | Job `sdk-drift` en `.github/workflows/ci.yml` (checkout + `sh scripts/check-sdk-drift.sh`) | Job agregado; resultado en el PR |
| Documentación | `docs/SDK_RELEASE_AND_DRIFT.md`: qué es el SDK de referencia, SemVer ligado al contrato, flujo de release con tag `sdk-v<semver>`, drift check, sincronización de los 3 repos (vendoreado hoy, paquete después) y enlace con la convergencia a monorepo; registro de releases §6 | Revisión documental |
| Evidencia de stage | `docs/F1_STAGE_SMOKE_EVIDENCE.md` §7: recordatorio P1–P9 y del test de DI pendiente en `avila-erp` | Revisión documental |

Compatibilidad: el contrato del SDK no cambia (mismos `EntitlementsClient.cs` y
`entitlements-client.ts` que consumen las apps vendoreados @ `c0cd888`); sólo se agregan metadatos
de empaquetado. `1.0.0` = contrato actual, como fija el roadmap.

## Matriz local (misma que CI, HEAD final de la rama)

Entorno: Windows 11, .NET SDK 10.0.405, Node 26.15.0, Docker 29.10.2.

- `dotnet build NexoLaboral.slnx -c Release -warnaserror`: 0 warnings, 0 errores.
- `dotnet format NexoLaboral.slnx --verify-no-changes`: sin cambios.
- Unit tests plataforma: 37/37.
- SDK .NET: 16/16; `dotnet pack` genera `NexoLaboral.Entitlements.Client.1.0.0.nupkg`.
- Integration tests PostgreSQL 18 (Docker, `scripts/test-integration.sh` con
  `MSYS_NO_PATHCONV=1`): 29/29.
- OpenAPI (Redocly 1.34.4, `--skip-rule=operation-4xx-response`): válida; 2 warnings cosméticos
  preexistentes (`info-license`, `no-server-example.com`).
- `docker compose -f deploy/compose.stage.yml config --quiet` (con `deploy/.env.example`): válido.
- `caddy validate` (imagen `caddy:2.8.4-alpine`, `MSYS_NO_PATHCONV=1`): `Valid configuration`.
- `sh scripts/check-sdk-drift.sh`: OK (checksums + versiones alineadas 1.0.0/1.0.0); test
  negativo de drift verificado (exit 1 con diff).
- Dashboard: `npm ci`, `npm run build`, `npm test`: Vitest 10/10.
- SDK TypeScript: `npm ci`, `tsc --noEmit`, Vitest 10/10.
- `bash deploy/stage-f1/validate-env.sh --self-test`: 32/32 fixtures de IP.

## Pendientes y riesgos aceptados

1. **Ningún paquete publicado todavía.** El empaquetado queda habilitado (csproj + package.json +
   drift check), pero no existe el workflow de publicación (`release-sdk.yml`) ni el tag
   `sdk-v1.0.0`. Publicar el primer paquete requiere decisión del owner (visibilidad del paquete,
   secretos `GITHUB_TOKEN` con permiso `packages: write`).
2. **Sin workflow de release todavía.** El flujo de `docs/SDK_RELEASE_AND_DRIFT.md` §2 describe el
   tag `sdk-v<semver>` → publicación; el workflow se agrega en el PR que publique el primer
   paquete, junto con la atestación de provenance.
3. **Drift de copias vendoreadas no verificado automáticamente en las apps.** El job `sdk-drift`
   verifica el SDK de referencia y la alineación de versiones; la comparación de las copias
   vendoreadas en los 3 repos contra el blob de su commit declarado sigue manual (lectura por API
   de GitHub queda para el workflow programado del roadmap). Este PR no toca los repos de las
   apps.
4. **Test de DI del guard con `Enabled=true` en `avila-erp` sigue pendiente** (heredado de F0.13
   riesgo 3): debe agregarse en un PR de `avila-erp`; el runbook §6.3 lo cubre en stage.
   Recordado en `docs/F1_STAGE_SMOKE_EVIDENCE.md` §7.
5. **Smoke de stage sigue sin ejecutarse** (P1–P9 de `docs/F1_STAGE_SMOKE_EVIDENCE.md` §3
   bloquean la ejecución en vivo; sin cambios en este PR).
6. **Publicación de paquetes y autenticación en consumidores.** Los builds Docker de las apps
   necesitarán el token de lectura de GitHub Packages como secreto de CI (nunca en imagen); riesgo
   ya anotado en el roadmap y vigente hasta la migración por app.
7. **Riesgos heredados sin cambios.** `platform.tenants` global sin RLS, GUC `app.tenant_id`,
   rate limiting en memoria, ejemplos OpenAPI estáticos, `42501` como 500, timer de
   `IdempotencyRetentionJob` sin test y tokens puente de vida corta siguen documentados en
   F0.3/F0.11/F0.12/F0.13.
