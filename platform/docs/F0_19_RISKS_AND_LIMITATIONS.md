# F0.19 — Auditoría posterior a PR #21 y preflight de release

**Corte:** 2026-12-29. PR #21 está mergeado en `main` (merge commit
`166175a830483be53b7876718b48e96ca0c2d891`). Esta auditoría es de solo lectura para
`convencion-aspire-ai`, `bp-laboral` y `avila-erp`; no ejecuta `git filter-repo`, no publica
paquetes, no crea tags y no accede al droplet.

## Resumen verificable

| Área | Estado observado |
|---|---|
| PRs abiertos | Ninguno en los cuatro repos al momento de la consulta |
| CI reciente | Verde en `nexolaboral-platform`, `convencion-aspire-ai`, `bp-laboral` y `avila-erp` |
| Workflow pendiente | Un run `Ops probe` de Convenciones permanece `queued` desde 2026-12-07; los runs recientes de ese workflow terminaron en verde |
| `sdk-v1.0.0` | No existe tag local/remoto ni GitHub release; último dry-run de `sdk-release.yml` verde (run 52546981667) |
| M4 / gitleaks | Secret scans recientes verdes; falta evidencia de escaneo completo del historial de cada repo |
| M7 / SDK | Las tres apps todavía tienen copias vendoreadas; la migración a paquetes fijados queda pendiente |
| M8 / Convenciones | Issues #137, #52 y #47 siguen abiertos |
| Smoke de stage | No ejecutado: falta acceso SSH/operador al droplet y evidencia real |

No se aprobó ni mergeó ningún PR, no se creó ni empujó ningún tag y no se modificaron archivos
de las tres apps.

## 1. Ramas residuales, PRs y workflows

- `bp-laboral`: los PR #101 y #102 asociados a `ui-redesign-saas-design-system` están
  **MERGED**. La rama remota ya no existe (GitHub devuelve 404); el clon local conserva una
  rama con 6 commits por delante de su remote-tracking ref y además contiene `.coda/` sin
  seguimiento. Se dejó intacta.
- `avila-erp`: PR #53 asociado a `feat/platform-guard-di-test` está **MERGED**. La rama remota
  ya no existe; el clon local conserva una rama con 1 commit por delante de su remote-tracking
  ref. Se dejó intacta.
- No hay PRs abiertos en ninguno de los cuatro repos. El único run no terminal encontrado es
  `convencion-aspire-ai` Ops probe #47900717542, `queued` desde el 7 de diciembre (sin jobs
  asignados). No se canceló ni se reintentó porque ese repo se mantiene en solo lectura.
- Las ejecuciones CI recientes consultadas están en verde. En particular, el CI de plataforma
  (52567452080) incluye `Secret scan (gitleaks)` en verde; Convenciones (52421733189) tiene
  `Secret scan` en verde; BP Laboral (52518425068) y Ávila ERP (52529292677) terminaron en verde.

## 2. Pre-check de `sdk-v1.0.0` (sin publicar)

- `gh release list` no muestra releases. No hay tag `sdk-v1.0.0` local ni remoto ni runs por
  evento `push` de ese tag. El ensayo `workflow_dispatch` más reciente relevante terminó verde:
  validate, pack de .NET y pack de TypeScript; los pasos de publicación fueron omitidos.
- `.github/workflows/sdk-release.yml` valida drift/versiones, construye y empaqueta ambos SDKs.
  Los jobs publicadores requieren `sdk-release`; este PR explicita `packages: write` solamente
  en los dos jobs de publicación y `contents: write` en el job que crea el GitHub release.
- El environment `sdk-release` existe. Su regla visible es de ramas protegidas y no devuelve
  required reviewers. No se encontró configuración de aprobación manual en la respuesta.
  Como el flujo se dispara con tags `sdk-v*`, falta confirmar que esa política admita el tag.
- **Límite de verificación:** los endpoints REST de permisos de Actions responden HTTP 403 al
  token disponible. No se pudo confirmar si una política de repo/org impide los permisos
  declarados en el workflow. El owner debe confirmar ese punto en Settings antes de etiquetar.

Comando PowerShell para el owner, **solo después de que este PR esté integrado, el environment
admita tags `sdk-v*` y la política Actions permita los scopes indicados**. Ejecutar en un clon
limpio de plataforma; el bloque aborta si falla un precheck o el tag ya existe. No fue ejecutado
durante esta auditoría:

```powershell
git fetch origin main
if ($LASTEXITCODE -ne 0) { throw "fetch failed" }
git switch main
if ($LASTEXITCODE -ne 0) { throw "switch failed" }
git pull --ff-only origin main
if ($LASTEXITCODE -ne 0) { throw "main is not fast-forwardable" }
$dirty = git status --porcelain
if ($dirty) { throw "worktree is not clean" }
$existingTag = git ls-remote --tags origin refs/tags/sdk-v1.0.0
if ($existingTag) { throw "sdk-v1.0.0 already exists on origin" }
git tag sdk-v1.0.0
if ($LASTEXITCODE -ne 0) { throw "tag creation failed" }
git push origin sdk-v1.0.0
if ($LASTEXITCODE -ne 0) { throw "tag push failed" }
```

Después del push, verificar el run de `sdk-release.yml`, el GitHub release y ambos paquetes. No
reintentar el tag ni publicar manualmente si falla un job: inspeccionar primero el error y
corregirlo en un PR.

## 3. M4, M7 y M8

### M4 — secretos e historial

Los scans de CI observados están verdes, pero no prueban por sí solos que todos los commits
históricos de cada repositorio se hayan escaneado. `gitleaks` no está instalado en esta máquina,
por lo que no se ejecutó el scan local completo. En el árbol de plataforma no se encontró un
`.env` real ni un archivo con nombre de secreto; solo existe `deploy/.env.example`. El hallazgo
de una DLL de `Microsoft.Extensions.Configuration.UserSecrets` bajo `bin/` es un nombre de
ensamblado, no un archivo de credenciales. Mantener M4 amarillo hasta completar y guardar
evidencia de un scan de historial completo por repo; cualquier secreto hallado requiere
rotación y decisión de remediación antes de cualquier importación histórica.

### M7 — consumo y drift del SDK

Las tres apps siguen consumiendo copias vendoreadas, no paquetes publicados. Plan por app,
mediante PR en el repo consumidor y sin cambios desde este PR:

1. Confirmar el release `1.0.0` y fijar `NexoLaboral.Entitlements.Client` / `@nexolaboral/entitlements-client`
   a versión exacta `1.0.0` desde GitHub Packages.
2. Retirar la copia vendoreada y su cabecera de procedencia; actualizar imports/usings.
3. Conservar los tests propios del gate/guard y verificarlos contra el paquete.
4. Habilitar Dependabot/Renovate para ese paquete; registrar commit/version y CI en cada app.

Hasta completar los tres PRs, mantener el plan de re-vendoreo y verificación de checksums de
`docs/SDK_RELEASE_AND_DRIFT.md`; el release por sí solo no cierra M7.

### M8 — issues abiertos en `convencion-aspire-ai`

- **#137 — Guía de primeros pasos:** falta una guía corta con los cuatro pasos del demo
  (incluida clasificación), capturas reales de staging y validación de alguien distinto al autor.
- **#52 — A5 piloto/preparación para producción:** falta evidencia de calidad con corpus humano
  anotado, evaluación de umbrales, piloto revisado al 100%, políticas de coste/datos y firma del
  Product Owner. El ciclo staging de #47 es prerrequisito.
- **#47 — P9 seguridad/aceptación IA:** el end-to-end en staging falla con
  `invalid_model_output`; no hay drill documentado de kill switch, verificación de secretos en
  logs reales ni aprobación de términos por proveedor. El issue también reporta precondiciones
  operativas de staging que impiden reprovisionar sin corregir el teardown.

## 4. Checklist de smoke desde un host con SSH

No se intentó SSH ni se usaron tokens. Ejecutar este bloque desde el host autorizado, completar
el runbook `docs/F1_STAGE_SMOKE_RUNBOOK.md` de forma secuencial y detenerse ante cualquier fallo.
No copiar valores secretos a terminal, logs, PR o evidencia:

```text
[ ] Confirmar ventana de stage, IP del operador en PLATFORM_ADMIN_ALLOWED_IPS y acceso SSH al droplet.
[ ] Con SSH, entrar al directorio desplegado (<REPO_DIR>); no imprimir deploy/.env ni copiarlo al host.
[ ] En el droplet: sh deploy/stage-f1/validate-env.sh
[ ] En el droplet: bash deploy/stage-f1/validate-env.sh --self-test
[ ] En el droplet: docker compose --env-file deploy/.env -f deploy/compose.stage.yml config --quiet
[ ] En el droplet: docker compose --env-file deploy/.env -f deploy/compose.stage.yml run --rm --no-deps platform-edge caddy validate --config /etc/caddy/Caddyfile --adapter caddyfile
[ ] En el droplet: docker compose --env-file deploy/.env -f deploy/compose.stage.yml up -d; revisar docker compose --env-file deploy/.env -f deploy/compose.stage.yml ps y confirmar solo edge publica 80/443.
[ ] Desde el host, definir STAGE y RUN; acuñar tokens de vida corta en el droplet y transferirlos por canal seguro, sin guardarlos en el historial.
[ ] Desde el host, seguir F1_STAGE_SMOKE_RUNBOOK.md §§1–6: allowlist, correlation IDs, kill switch, fail-closed y guard de Ávila.
[ ] Capturar solo status, correlation IDs, source/reason y timestamps; invalidar/descartar tokens y adjuntar evidencia sin secretos.
```

## Bloqueos y cierre

La integración al monorepo sigue bloqueada: M4 requiere evidencia de historial, M7 sigue
vendoreado, M8 tiene tres issues abiertos y M5 requiere elegir y documentar una ruta de ejecución
en clon desechable con decisión explícita del owner.
El smoke requiere el host con SSH y una ventana autorizada. El paso de release queda preparado,
pero el owner no debe ejecutar el comando de tag hasta confirmar la política de permisos de
Actions, que el environment acepta tags `sdk-v*` y que `main` esté limpia y actualizada.
