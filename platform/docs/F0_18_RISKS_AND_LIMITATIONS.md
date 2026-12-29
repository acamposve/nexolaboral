# F0.18 — Riesgos y limitaciones (post-release SDK y pre-migración: M1 cerrado, M5 alternativas)

Estado: rama `chore/post-release-verify-and-m1-sync`, PR hacia `main` en el repositorio exacto
`acamposve/nexolaboral-platform`, creada desde `main` en `252ad7b` (merge del PR #20). No
modifica `avila-erp`, `bp-laboral` ni `convencion-aspire-ai`; no ejecuta `git filter-repo`;
respeta `CONSTITUTION.md`, ADR-001..ADR-004 y `docs/DB_ROLES.md` (PostgreSQL único sin Supabase,
tenant resuelto por servidor, fail-closed, cero tablas compartidas o FKs entre apps).

## Qué se implementó

| Área | Implementación | Verificación |
|---|---|---|
| Verificación post-release SDK | `docs/SDK_RELEASE_AND_DRIFT.md` §6: estado real del release `sdk-v1.0.0` verificado con `gh` (sin tag, sin run por push de tag, sin release, sin paquete publicado) y registrado | `gh run list`, `git ls-remote --tags`, `gh release list`, `gh api users/acamposve/packages` |
| Sincronización M1 | `git fetch --all --tags` + `git pull --ff-only origin main` en los 4 repos, sin tocar código | Los 4 repos fast-forwarded sin divergencias; árboles limpios |
| Alternativa M5 | `docs/MONOREPO_AND_SINGLE_DROPLET_ROADMAP.md`: tres vías documentadas (contenedor efímero, job de CI, host Fedora) con el bloqueo explícito mantenido hasta M1–M8 100% verde | Revisión documental |

## Estado M1–M8 tras esta iteración

| # | Estado anterior | Estado actual | Cambio |
|---|---|---|---|
| M1 | 🟡 | 🟢 | Los 4 repos fast-forwarded a `origin/main` sin divergencias; árboles limpios |
| M2 | 🟢 | 🟢 | Sin cambios (0 PRs abiertos) |
| M3 | 🟢 | 🟢 | Sin cambios (sin tags; `sdk-v1.0.0` sigue pendiente de etiquetar) |
| M4 | 🟡 | 🟡 | Sin cambios: el job `secret-scan` de plataforma ya corre en CI (verde en PR #20); escaneo de historial completo de las apps pendiente de sus propios CI |
| M5 | 🔴 | 🔴 (con alternativa documentada) | `git-filter-repo` sigue sin instalar en la máquina Windows; documentadas 3 vías sin instalación local (contenedor efímero, job de CI, host Fedora) |
| M6 | 🟢 | 🟢 | Sin cambios |
| M7 | 🟡 | 🟡 | Sin cambios: las 3 apps siguen vendoreando (fase intermedia pendiente) |
| M8 | 🟡 | 🟡 | Sin cambios: 3 issues abiertos en convencion-aspire-ai (#137, #52, #47) |

## Pendientes y riesgos aceptados

1. **El release `sdk-v1.0.0` sigue pendiente de la acción manual del owner.** Verificado
   (2026-12-29): no hay tag, no hay run por push de tag, no hay GitHub release ni paquete
   publicado. Acción: `git tag sdk-v1.0.0 && git push origin sdk-v1.0.0` desde `main`
   actualizada y aprobar el environment `sdk-release` cuando los jobs de publicación queden en
   espera (`docs/SDK_RELEASE_AND_DRIFT.md` §6/§7.4).
2. **Permisos de `GITHUB_TOKEN` sin verificar en vivo** (heredado de F0.16): el primer intento
   de publicación puede fallar (fail-closed) si el repo usa permisos de solo-lectura por
   defecto; se ajusta en Settings o con `permissions: packages: write` en el workflow.
3. **Smoke real en el droplet sigue sin ejecutarse** (P1–P9 sin cambios; sin acceso al droplet
   desde esta máquina). Es el bloqueante principal de la fase F1: sin smoke no hay evidencia de
   que el stack de plataforma está sano en stage, y P2/P5/P8 dependen de acceso real al droplet.
4. **Migración a monorepo no comienza**: M1 ahora en verde, pero M4/M7/M8 en amarillo y M5 en
   rojo; el primer `git filter-repo` (por la vía que sea) requiere M1–M8 100% verde y decisión
   explícita del owner.
5. **Riesgos heredados sin cambios.** Tokens puente de vida corta, rate limiting en memoria,
   `platform.tenants` global sin RLS, drift de copias vendoreadas verificado manualmente y demás
   pendientes siguen documentados en F0.3/F0.11/F0.12/F0.13/F0.14/F0.15/F0.16.
