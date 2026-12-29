# Release y control de drift del SDK

**Estado:** operativo para el repo de plataforma; la publicación en GitHub Packages queda
habilitada con este PR pero **no se ha publicado ningún paquete todavía** (no hay tag
`sdk-v*`). Este documento define cómo se versiona, publica y sincroniza el SDK de referencia
entre `nexolaboral-platform` y las tres apps, y cómo enlaza con la convergencia futura
(`docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md`).

**Alcance:** sólo `nexolaboral-platform`. No modifica `convencion-aspire-ai`, `avila-erp` ni
`bp-laboral`; sus copias vendoreadas siguen vigentes hasta su migración por app (§4).

---

## 1. Qué es "el SDK de referencia"

| SDK | Fuentes | Paquete | Registro |
|---|---|---|---|
| .NET | `sdk/dotnet/NexoLaboral.Entitlements.Client/` | `NexoLaboral.Entitlements.Client` | GitHub Packages (NuGet) de `acamposve` |
| TypeScript | `sdk/typescript/entitlements-client.ts` | `@acamposve/entitlements-client` | GitHub Packages (npm) |

La superficie de contrato la definen estos archivos (los que checksuma el drift check):

- `sdk/dotnet/NexoLaboral.Entitlements.Client/EntitlementsClient.cs`
- `sdk/dotnet/NexoLaboral.Entitlements.Client/NexoLaboral.Entitlements.Client.csproj`
- `sdk/typescript/entitlements-client.ts`
- `sdk/typescript/package.json`

Reglas de contrato (`docs/SDK_INTEGRATION_CONTRACT.md`): caché ≤ 60 s por
`(app, tenant, capability)`, fail-closed, kill switch nunca cacheado. Cualquier cambio en esa
semántica o en la forma de `EntitlementDecision` es **breaking** ⇒ versión mayor.

## 2. Versionado y release

- **SemVer estricto ligado al contrato.** `1.0.0` = contrato actual. La versión mayor del SDK
  corresponde a la versión de la API (`/v1`).
- **Una línea de versión compartida:** el `.csproj` (`<Version>`) y el `package.json`
  (`"version"`) deben coincidir; el drift check lo verifica en cada PR.
- **Un tag por release:** `sdk-v<semver>` en `nexolaboral-platform` dispara
  `.github/workflows/sdk-release.yml`: construye, testea (mismos jobs SDK de CI), empaqueta y
  publica en GitHub Packages. Sin publicación local.
- **Procedencia:** `ContinuousIntegrationBuild` + `Deterministic` + `PublishRepositoryUrl` en el
  csproj; `files`/`publishConfig` en el package.json. La atestación de build (provenance) se
  agrega al workflow de release cuando se publique el primer paquete.

Flujo de release:

```text
PR que cambia sdk/  →  bump de versión en csproj + package.json (mismo PR)
                    →  sh scripts/check-sdk-drift.sh --update  (mismo PR)
                    →  merge a main
                    →  git tag sdk-v<semver> && git push origin sdk-v<semver>
                    →  CI construye, testea y publica en GitHub Packages
                    →  docs/SDK_RELEASE_AND_DRIFT.md §6 (registro) se actualiza
```

## 3. Chequeo de drift en CI

Job `sdk-drift` (`.github/workflows/ci.yml`) ejecutando `scripts/check-sdk-drift.sh`:

1. **Checksums:** SHA-256 de las fuentes del SDK de referencia contra
   `scripts/sdk-drift-manifest.txt`. Si el SDK cambia sin refrescar el manifiesto, el job falla
   y el PR no puede mergearse sin bump de versión + manifiesto nuevo.
2. **Alineación de versiones:** `.csproj <Version>` y `package.json "version"` deben ser
   idénticos (misma línea SemVer para ambos paquetes).

El manifiesto (`scripts/sdk-drift-manifest.txt`) se regenera **sólo** en el PR de release con
`sh scripts/check-sdk-drift.sh --update`; un PR que cambia el SDK sin actualizar el manifiesto
falla el job.

## 4. Sincronización de los 3 repos

Hoy (fase actual, copias vendoreadas):

| Repo | Copia vendoreada | Cabecera de procedencia |
|---|---|---|
| `convencion-aspire-ai` | `EntitlementsClient.cs` @ `c0cd888` | `Vendored from acamposve/nexolaboral-platform@<sha>` |
| `avila-erp` | copia @ `c0cd888` | ídem |
| `bp-laboral` | copia (PR #103) | ídem |

Regla mientras dure la fase actual (sin tocar las apps desde este repo): al cambiar el SDK aquí,
el PR debe listar los tres repos como consumidores a re-vendorear, y el drift check de esta
plataforma queda verde sólo con el manifiesto actualizado. La verificación del lado app es
manual: comparar la copia vendoreada contra el blob del commit declarado en su cabecera
(`git show <sha>:<path>`).

Migración por app (un PR por repo, **en el repo de la app**; ver roadmap §Fase intermedia):

1. Agregar referencia al paquete con versión **fijada** (`1.0.0`, sin rangos flotantes).
2. Borrar la copia vendoreada y su cabecera; ajustar `using`/imports.
3. Mantener los tests de gate/guard de la app (ahora contra el paquete).
4. Activar Dependabot/Renovate sólo para el paquete del SDK.

## 5. Enlace con la convergencia a monorepo

- El paquete versionado es el **contrato** que sobrevive a la migración: en el monorepo las apps
  referenciarán el SDK por `ProjectReference`/workspace, pero la versión SemVer se mantiene, así
  que el contrato sigue explícito y auditable.
- El manifiesto de checksums deja de ser necesario cuando no queden copias vendoreadas; el job
  `sdk-drift` pasa entonces a verificar sólo la alineación de versiones .NET/TS.
- El historial de releases (`sdk-v*`) es la línea de tiempo del contrato que el monorepo hereda;
  los tags `sdk-v*` se conservan tras la importación de historia.

## 6. Registro de releases

| Versión | Tag | Fecha | Cambios | Consumidores sincronizados |
|---|---|---|---|---|
| 1.0.0 | `sdk-v1.0.0` (**PUBLISHED**) | 2026-12-29 | Contrato base de `c0cd888`; empaquetado habilitado en PR #17; preflight cerrado en PR #20; scope npm corregido en PR #23 | pendiente: convencion-aspire-ai, avila-erp, bp-laboral |

**Estado verificado — PUBLISHED (2026-12-29, run
[52583843871](https://github.com/acamposve/nexolaboral-platform/actions/runs/52583843871)):**
el release `sdk-v1.0.0` está publicado con ambos paquetes:

- **NuGet:** `NexoLaboral.Entitlements.Client 1.0.0` en
  `https://nuget.pkg.github.com/acamposve/index.json`. Publicado en el primer intento (run
  52571949586); el re-run lo confirmó con `--skip-duplicate` ("Version 1.0.0 ... has already
  been pushed", no-op seguro).
- **npm:** `@acamposve/entitlements-client@1.0.0` publicado en el run 52583843871 (log
  `+ @acamposve/entitlements-client@1.0.0`); el scope `@nexolaboral` del primer intento nunca
  llegó a publicarse (403 `owner not found` antes de subir nada).
- **GitHub release:** [sdk-v1.0.0](https://github.com/acamposve/nexolaboral-platform/releases/tag/sdk-v1.0.0)
  con ambos assets adjuntos (`NexoLaboral.Entitlements.Client.1.0.0.nupkg`,
  `acamposve-entitlements-client-1.0.0.tgz`), creada por `github-actions[bot]`.
- Los 6 jobs del run en success; environment `sdk-release` aprobado por el owner.

Consumidores: las tres apps siguen con copia vendoreada; la migración a `PackageReference`
`1.0.0` es el paso inmediato (plan en `docs/F0_21_RISKS_AND_LIMITATIONS.md`).

## 7. Preflight del primer release (`sdk-v1.0.0`)

Pasos exactos, en orden. El ensayo `dry_run` no publica. Antes del primer tag, confirmar que la
política del environment `sdk-release` admite deployments iniciados por tags `sdk-v*` y que la
política Actions permite los scopes por job declarados abajo.

### 7.1 Confirmar el environment `sdk-release` antes de etiquetar

1. El environment `sdk-release` ya existe. Su regla visible permite deployments desde ramas
   protegidas; no hay una regla de required reviewers visible en la respuesta de GitHub. Como el
   release se inicia con un tag, el owner debe confirmar que la regla permite `sdk-v*`; no se
   validó creando un tag.
2. Los jobs `publish-dotnet` y `publish-typescript` declaran `packages: write`; `release`
   declara `contents: write`. El resto del workflow conserva `contents: read` como permiso
   global mínimo.
3. La lectura de **Settings → Actions → General → Workflow permissions** devuelve HTTP 403 para
   el token de auditoría. El owner debe confirmar que la política del repo/org permite esos
   permisos por job. No se debe etiquetar si la política limita los scopes o si el environment
   no acepta tags `sdk-v*`.

### 7.2 Ensayo general con `workflow_dispatch` (`dry_run: true`)

> **Ejecutado (2026-12-29, PR #20):** el ensayo real corrió en el run
> [52546981667](https://github.com/acamposve/nexolaboral-platform/actions/runs/52546981667)
> (`workflow_dispatch`, `dry_run: true`, rama `chore/sdk-dry-run-and-m1-m8-audit`): `validate`,
> `pack-dotnet` y `pack-typescript` en verde; `publish-dotnet`, `publish-typescript` y `release`
> **skipped** (ningún paso de publicación ejecutado). Artefactos verificados: `.nupkg`
> (`Id=NexoLaboral.Entitlements.Client`, `Version=1.0.0`, `Repository` →
> `acamposve/nexolaboral-platform`, `README.md` incluido, DLL `net10.0`) y `.tgz`
> (`package/package.json` + `package/entitlements-client.ts`, nada fuera del allowlist `files`).
> El ensayo destapó y corrigió 4 defectos del workflow (ver §7.5).

```bash
# 1. Ensayo (dry_run es el default del input; no publica nada):
gh workflow run sdk-release.yml --repo acamposve/nexolaboral-platform --ref main -f dry_run=true

# 2. Seguir la corrida:
gh run list --repo acamposve/nexolaboral-platform --workflow sdk-release --limit 1
gh run watch <run-id> --repo acamposve/nexolaboral-platform
```

Criterios de salida del ensayo (todos obligatorios):

- `validate` en verde: drift check OK y versiones .NET/TS alineadas (en `workflow_dispatch` no
  hay tag; el chequeo tag-vs-versión sólo aplica en la corrida por tag).
- `pack-dotnet` en verde: build+test Release `-warnaserror` y artefacto `nuget-package`
  (`NexoLaboral.Entitlements.Client.1.0.0.nupkg`) presente en el run.
- `pack-typescript` en verde: `npm ci`, `tsc --noEmit`, vitest, y artefacto `npm-tarball`
  (`nexolaboral-entitlements-client-1.0.0.tgz`).
- Ningún paso de publicación ejecutado (`dry_run: true`); GitHub Packages sin cambios.

### 7.3 Validar los artefactos antes de etiquetar

```bash
gh run download <run-id> --repo acamposve/nexolaboral-platform \
  -n nuget-package -D dist-check
gh run download <run-id> --repo acamposve/nexolaboral-platform \
  -n npm-tarball -D dist-check
```

- **`.nupkg`** (es un zip): abrir y verificar que incluye el ensamblado y `README.md`; leer
  `<metadata>` del `.nupkg` interno y confirmar `Id=NexoLaboral.Entitlements.Client`,
  `Version=1.0.0`, `RepositoryUrl` apuntando a `acamposve/nexolaboral-platform`.
- **`.tgz`**: `tar -tzf` y confirmar que sólo contiene `package/entitlements-client.ts`,
  `package/package.json` (y README si se agrega); nada fuera del allowlist `files`.
- Instalación de humo (opcional pero recomendada): en un proyecto desechable,
  `dotnet add package NexoLaboral.Entitlements.Client --source <ruta local del nupkg>` y
  `npm install <ruta del tgz>`; compilar y evaluar una decisión contra un stub.

### 7.4 Etiquetar `sdk-v1.0.0` (sólo tras el ensayo en verde)

```bash
git tag sdk-v1.0.0 && git push origin sdk-v1.0.0
# El workflow valida y empaqueta; los jobs de publicación usan sdk-release y los scopes
# explícitos del workflow. No se observan required reviewers en el environment actual.
# Verificar después: paquete visible en github.com/acamposve?tab=packages y release con
# nupkg+tgz adjuntos; actualizar §6 (registro de releases) en el mismo PR de seguimiento.
```

Si algo falla en la corrida real: borrar el tag (`git push origin :refs/tags/sdk-v1.0.0`),
corregir y re-etiquetar; los paquetes ya publicados en GitHub Packages no se borran
(inmutables), por eso el ensayo `dry_run` es obligatorio antes del primer tag.

### 7.5 Defectos corregidos durante el ensayo (2026-12-29, PR #20)

El primer ensayo real no llegó a ejecutarse: el workflow tenía 4 defectos que el ensayo
`dry_run` destapó (exactamente su propósito). Todos corregidos en PR #20:

1. **`environment:` a nivel de step** (HTTP 422 al disparar; GitHub Actions sólo lo acepta a
   nivel de job). Los pasos de publicación viven ahora en jobs dedicados `publish-dotnet` /
   `publish-typescript` con `environment: sdk-release`, gated a `push && !dry_run`; el job
   `release` también lo lleva a nivel de job. Un dispatch manual nunca toca el environment.
2. **Chequeo tag-vs-versión en `workflow_dispatch`:** comparaba `GITHUB_REF_NAME` (el nombre de
   la rama en un dispatch) contra la versión del SDK ⇒ todo ensayo fallaba. Ahora corre sólo en
   push de tags.
3. **`dotnet build sdk/dotnet`** sin `.sln` en ese directorio (MSB1003): se construye el csproj
   de tests explícitamente.
4. **`dotnet pack -o`** en el runner ubuntu con .NET 10: el CLI convierte `-o` en un argumento
   posicional `PackageOutputPath=...` que MSBuild mal-parsea como segundo proyecto (MSB1008);
   y un `PackageOutputPath` relativo se resuelve contra el directorio del proyecto, no contra el
   cwd. Solución: `-p:PackageOutputPath="$GITHUB_WORKSPACE/dist/dotnet"`.

Adicionalmente, la validación de artefactos (§7.3) destapó que el `package.json` del SDK
TypeScript llevaba `"private": true`, que habría hecho fallar `npm publish` en el release real;
retirado en PR #20 con el manifiesto de drift regenerado.
