# F0.13 — Riesgos y limitaciones (runbook de smoke F1 y plan de convergencia)

Estado: rama `chore/f1-stage-smoke-and-consolidation-plan`, PR #15 hacia `main` en el
repositorio exacto `acamposve/nexolaboral-platform`, creada desde `main` en `c0cd888` (merge del
PR #14). Sólo documentación: no cambia código, migraciones, compose ni Caddyfile. No modifica
`avila-erp`, `bp-laboral` ni `convencion-aspire-ai`; respeta `CONSTITUTION.md`, ADR-001..ADR-004 y
`docs/DB_ROLES.md` (PostgreSQL único sin Supabase, tenant resuelto por servidor, fail-closed, cero
tablas compartidas o FKs entre apps).

## Qué se agregó

| Documento | Contenido |
|---|---|
| `docs/F1_STAGE_SMOKE_RUNBOOK.md` | Pasos exactos y criterios binarios para el droplet único con Caddy: precondiciones, allowlist admin en el borde (incluido XFF falsificado), `X-Correlation-ID` extremo a extremo, kill switch sin caché en `convenciones.worker.process` (niveles capability/app/global, tiempos de activación y desactivación), fail-closed del lado app y verificación de que `DisabledCommandEntitlementGuard` no aplica con `Enabled=true` en Ávila |
| `docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md` | Estrategia en fases: 4 repos + 1 droplet (F1) → paquetes SDK SemVer en GitHub Packages para cortar el drift → monorepo con path filters, CODEOWNERS y un solo stack Compose en el droplet; invariantes que ninguna fase relaja |
| `docs/F0_13_RISKS_AND_LIMITATIONS.md` | Este registro: matriz local, CI y pendientes |

## Estado de los repos relacionados (lectura, 2026-12-29)

| Repo | `origin/main` | Integración F1 |
|---|---|---|
| `acamposve/nexolaboral-platform` | `c8c4bf4` (PR #15) | Runbook de smoke F1 y roadmap de convergencia en `main` |
| `acamposve/convencion-aspire-ai` | PR #175 merged 2026-12-29 | Gate del worker integrado; SDK vendoreado |
| `acamposve/avila-erp` | PR #52 merged 2026-12-29 | Command guards + gate; SDK vendoreado |
| `acamposve/bp-laboral` | PR #103 merged 2026-12-29 | RLS de tenant + gate del SDK en `main` |

Actualización (rama `docs/f1-stage-smoke-evidence`): los cuatro PRs de F1 están merged (merges
manuales del owner). La ejecución del runbook en el droplet sigue pendiente por entorno; el
paquete de evidencia con precondiciones faltantes (P1–P9) y el borrador de reporte está en
`docs/F1_STAGE_SMOKE_EVIDENCE.md`.

## Matriz local (misma que CI, HEAD de la rama)

Entorno: Windows 11, .NET SDK 10.0.405, Node 26.15.0, Docker 29.10.2.

- `dotnet build NexoLaboral.slnx -c Release --no-restore -warnaserror`: 0 warnings, 0 errores.
- `dotnet format NexoLaboral.slnx --verify-no-changes`: sin cambios.
- Unit tests plataforma: 37/37.
- SDK .NET (build `-warnaserror` + tests): 16/16.
- Integration tests PostgreSQL 18 (Docker, `scripts/test-integration.sh`): 29/29.
- OpenAPI (Redocly 1.34.4, `--skip-rule=operation-4xx-response`): válida; 2 warnings cosméticos
  preexistentes (`info-license`, `no-server-example.com`).
- `docker compose -f deploy/compose.stage.yml config --quiet` (con `deploy/.env.example`): válido.
- `caddy validate` (imagen `caddy:2.8.4-alpine`) con allowlist por defecto y con allowlist
  personalizada (`203.0.113.10 198.51.100.0/24`): `Valid configuration` en ambos.
- `sh deploy/stage-f1/verify-admin-allowlist.sh`: 403 desde IP no autorizada y 200 (upstream de
  prueba) desde IP autorizada.
- Dashboard: `npm ci`, `npm run build`, `npm test`: Vitest 10/10.
- SDK TypeScript: `npm ci`, `tsc --noEmit`, Vitest 10/10.
- `bash deploy/stage-f1/validate-env.sh --self-test`: 32/32 fixtures de IP.

Notas de ejecución local en Windows (no afectan a CI, que corre en Ubuntu):

- `scripts/test-integration.sh` necesita `MSYS_NO_PATHCONV=1` en Git Bash; sin él, Git Bash
  reescribe `/scripts/migrate.sh` del `docker exec` a una ruta de Windows y el script sale con 2.
- `verify-admin-allowlist.sh` usa `--network host`, que en Docker Desktop no es alcanzable desde
  el host Windows. Se ejecutó dentro de un contenedor `alpine:3.20` (docker-cli, curl, python3)
  en la red host de la VM, con el repo montado en `/run/desktop/mnt/host/c/...` para que el bind
  mount de la Caddyfile resuelva en el daemon. Mismo script, sin modificaciones.

CI del PR #15: ver los checks del HEAD final de la rama en el PR; el resultado (8 jobs) se registra en la
descripción del PR para no mover el HEAD verificado con un commit adicional.

## Pendientes y riesgos aceptados

1. **El runbook no se ejecutó en el droplet real.** Fija pasos y criterios; la evidencia (status,
   correlation ids, tiempos) debe adjuntarse al PR de admisión. Hasta entonces F1 en stage no
   está verificado end-to-end. La ejecución en vivo quedó bloqueada por entorno en la preparación
   del 2026-12-29 (sin acceso SSH al droplet, sin `deploy/.env`, sin imagen de Ávila); las
   precondiciones faltantes P1–P9 y el borrador de reporte están en
   `docs/F1_STAGE_SMOKE_EVIDENCE.md`.
2. **Latencia de activación del kill switch = TTL de la última decisión permitida.** El SDK no
   cachea decisiones de kill switch, pero un `allowed` cacheado sigue vigente hasta
   `CacheTtlSeconds` (30 s por defecto, techo 60 s) por proceso. La desactivación es inmediata.
   El runbook (§4.5/§4.7) mide ambos tiempos. Si el owner necesita freno instantáneo, la opción
   es bajar el TTL del worker o invalidar caché por push; no hay mecanismo de push en F1.
   `deploy/stage-f1/SMOKE_CHECKLIST.md` §2 describe sólo la desactivación; el runbook es la
   referencia operativa para ambos sentidos.
3. **Sin test de DI para el guard con `Enabled=true` en Ávila.** Los tests de `avila-erp` cubren
   el guard desactivado, el guard de plataforma y la política de configuración, pero ninguno
   resuelve `ICommandEntitlementGuard` desde el contenedor con `Enabled=true` y afirma que no es
   `DisabledCommandEntitlementGuard`. El runbook §6.3 lo cubre en stage; el test debe agregarse en
   un PR de `avila-erp` (fuera de este PR). Con `Enabled=true` y configuración válida el guard
   activo debe ser `PlatformCommandEntitlementGuard`; `DisabledCommandEntitlementGuard` sólo
   corresponde a `Enabled=false` (permite con `source: "disabled"`).
4. **Ávila no es desplegable en el droplet.** No tiene Dockerfile ni servicio Compose; §6 se
   ejecuta con Ávila corriendo donde su owner lo despliegue, apuntando al stage de plataforma.
5. **bp-laboral PR #103 merged (2026-12-29).** La integración de BP Laboral ya está en su `main`;
   el runbook no la incluye todavía en sus pasos y el roadmap la marca como criterio de salida de
   la fase F1.
6. **Tokens puente de vida corta.** Operator y service tokens expiran en ≤ 900 s
   (`MaxLifetimeSeconds`). El worker de Convenciones con token estático queda fail-closed (401) al
   vencer; la emisión/rotación automática a `ServiceTokenFile` sigue pendiente (ADR-001, OIDC).
7. **Drift del SDK vendoreado.** Convenciones y Ávila tienen copias @ `c0cd888`; BP Laboral la
   tendrá al mergear #103. Cualquier cambio del SDK exige re-vendorear a mano en tres repos hasta
   la fase intermedia del roadmap (paquetes SemVer). No hay control automático de drift todavía.
8. **Roadmap sin ejecución ni ADR.** La convergencia a paquetes y luego a monorepo es un plan
   registrado; la publicación en GitHub Packages, la importación de repos con historia y el
   archivado de los repos originales requieren decisión explícita del owner y, para el monorepo,
   un ADR que fije las reglas de arquitectura que reemplazan la frontera del repo.
9. **Kill switch de plataforma frena sólo claims del worker.** Recuperación de leases y sweepers
   de Convenciones siguen bajo `Worker__Enabled` (riesgo aceptado en su PR #175).
10. **Riesgos heredados sin cambios.** `platform.tenants` global sin RLS, GUC `app.tenant_id` como
    defensa en profundidad, rate limiting en memoria con ventana fija, ejemplos OpenAPI estáticos,
    `42501` como 500 y la ausencia de test del timer de `IdempotencyRetentionJob` siguen
    documentados en F0.3/F0.11/F0.12.
