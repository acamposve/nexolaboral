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
| TypeScript | `sdk/typescript/entitlements-client.ts` | `@nexolaboral/entitlements-client` | GitHub Packages (npm) |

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
- **Un tag por release:** `sdk-v<semver>` en `nexolaboral-platform` dispara el workflow de
  publicación (futuro `release-sdk.yml`): construye, testea (mismos jobs SDK de CI), empaqueta y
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
| 1.0.0 | `sdk-v1.0.0` (pendiente de publicar) | 2026-12-29 | Contrato base de `c0cd888`; empaquetado habilitado en PR #17 | pendiente: convencion-aspire-ai, avila-erp, bp-laboral |
