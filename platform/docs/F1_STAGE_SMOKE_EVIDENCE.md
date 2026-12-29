# F1 — Paquete de evidencia de smoke en stage (borrador)

**Estado:** borrador; **no ejecutado en el droplet real**. Este documento registra las
precondiciones que faltan para ejecutar `docs/F1_STAGE_SMOKE_RUNBOOK.md` en el droplet de stage y
el esqueleto del reporte que se completará durante la corrida. La ejecución en vivo queda bloqueada
por entorno, no por el runbook.

**Fecha de preparación:** 2026-12-29 · **Rama:** `docs/f1-stage-smoke-evidence` · **Base:** `main`
en `c8c4bf4` (merge del PR #15).

---

## 1. Estado de admisión de F1 (verificado con `gh`, 2026-12-29)

| Repo | PR | Estado | Título |
|---|---|---|---|
| `acamposve/nexolaboral-platform` | [#15](https://github.com/acamposve/nexolaboral-platform/pull/15) | MERGED 2026-12-29 12:16 UTC | Runbook de smoke F1 + roadmap de convergencia |
| `acamposve/convencion-aspire-ai` | [#175](https://github.com/acamposve/convencion-aspire-ai/pull/175) | MERGED 2026-12-29 01:01 UTC | Gate del worker integrado |
| `acamposve/avila-erp` | [#52](https://github.com/acamposve/avila-erp/pull/52) | MERGED 2026-12-29 11:47 UTC | Command guards + gate de entitlements |
| `acamposve/bp-laboral` | [#103](https://github.com/acamposve/bp-laboral/pull/103) | MERGED 2026-12-29 12:15 UTC | RLS de tenant + gate del SDK |

Los cuatro PRs de F1 están en `main` de sus repos. Ningún PR fue mergeado ni aprobado por el
agente; los merges son manuales del owner.

## 2. Higiene del árbol (verificado)

- `git ls-files` no contiene `deploy/.env`, `env.stage-f1` ni ningún `.env` real: sólo
  `deploy/.env.example` y `deploy/stage-f1/env.stage-f1.example`, con placeholders
  `REPLACE_WITH_*` / `replace-with-*` (sin secretos).
- Sin archivos `.pem`/`.key` ni credenciales versionadas; los archivos con "token"/"secret" en el
  nombre son código de emisión/validación y sus tests.
- `git status` limpio salvo `.coda/` (artefactos locales del agente, no versionados).

## 3. Precondiciones faltantes para ejecutar el runbook

Cada ítem bloquea la ejecución en vivo; el runbook es fail-closed y no se inicia hasta cerrarlos.

| # | Precondición | Estado | Desbloquea |
|---|---|---|---|
| P1 | Droplet de stage accesible por SSH desde esta máquina (host no registrado; `known_hosts` sólo tiene `github.com`) | ❌ Falta | §1–§7 completos |
| P2 | `deploy/.env` real en el droplet (sin `REPLACE_WITH_*`, con `PLATFORM_KNOWN_PROXIES` y `PLATFORM_ADMIN_ALLOWED_IPS` con la IP de egreso del operador) | ❌ Falta (no hay `deploy/.env` local ni copia accesible) | §1.1, §2 |
| P3 | Stack de plataforma levantado y sano (`platform-postgres`, `platform-migrator`, `platform-api`, `platform-dashboard`, `platform-edge`) | ❌ Sin acceso, no verificable | §1.5–§1.10 |
| P4 | Tenant `convenciones` con mapeo 1:1 a la `company` piloto, feature definition, plan entitlement, tenant entitlement y flag de `convenciones.worker.process` provisionados | ❌ Pendiente del owner | §4 |
| P5 | Service token `v1.*` de `convenciones` y operator token acuñados en el droplet (vida ≤ 900 s) | ❌ Requiere P1+P2 | §0, §4 |
| P6 | Worker de Convenciones desplegado en stage apuntando a `$STAGE` con `ServiceTokenFile` y scope de compañía | ❌ Requiere despliegue del owner | §4.5, §4.7 |
| P7 | Imagen/despliegue de Ávila apuntando a `$STAGE` (Ávila no tiene Dockerfile ni servicio Compose; corre donde su owner lo despliegue) | ❌ No existe | §6 completo |
| P8 | Tenant `avila` mapeado, capability `avila.sales.command` provisionada y concedida, service token de `avila` | ❌ Pendiente del owner | §6.3–§6.5 |
| P9 | Ventana coordinada con el owner para el kill switch global `*` (§4.8 deniega todas las apps mientras esté activo) | ❌ Pendiente de agendar | §4.8 |

## 4. Borrador de reporte de corrida (a completar en el droplet)

Formato por paso: `paso · resultado (✅/❌) · evidencia (status, correlation id, tiempo)`.
Reglas de sanitización del runbook: nunca tokens, `Authorization`, secretos de `deploy/.env` ni
datos de clientes; sólo status HTTP, `X-Correlation-ID`, `source`/`reason` y timestamps.

```markdown
## Corrida: smoke-f1-<RUN> — <fecha UTC> — operador: <nombre>

### §1 Precondiciones del droplet
| Paso | Resultado | Evidencia |
|---|---|---|
| 1.1 validate-env.sh | | |
| 1.2 self-test | | |
| 1.3 compose config | | |
| 1.4 caddy validate | | |
| 1.5 stack up + ps | | |
| 1.6 5432 no expuesto | | |
| 1.7 migraciones | | |
| 1.8 /health/ready | | |
| 1.9 /version = PLATFORM_COMMIT | | |
| 1.10 headers de seguridad | | |

### §2 Allowlist admin
| 2.1 403 IP no autorizada | | |
| 2.2 403 con XFF falsificado | | |
| 2.3 403 con token válido | | |
| 2.4 401 IP autorizada sin token | | |
| 2.5 200 con operator token | | |
| 2.6 /health 200 desde IP no admin | | |
| 2.7 verify-admin-allowlist.sh | | |

### §3 X-Correlation-ID
| 3.1 ausente → generado | | |
| 3.2 eco válido | | |
| 3.3 400 carácter inválido | | |
| 3.4 400 dos valores | | |
| 3.5 400 129 chars | | |
| 3.6 persistido en /v1/admin/changes | | |
| 3.7 propagado por apps | | |

### §4 Kill switch convenciones.worker.process
| 4.1 línea base allowed=true | | |
| 4.2 activar capability | | |
| 4.3 denegación inmediata | | |
| 4.4 API no cachea (3 llamadas) | | |
| 4.5 worker deja de reclamar ≤ TTL | | tiempo: ____ s |
| 4.6 desactivar | | |
| 4.7 reanuda en siguiente ciclo | | tiempo: ____ s |
| 4.8 niveles app y global | | |
| 4.9 estado final | | |

### §5 Fail-closed del lado app
| 5.1 token vencido → 401 | | |
| 5.2 app no mapeada → 403 | | |
| 5.3 plataforma caída → fail_closed | | |

### §6 Ávila: DisabledCommandEntitlementGuard no aplica con Enabled=true
| 6.1 arranque con config incompleta falla | | |
| 6.2 arranque válido evalúa | | |
| 6.3 kill switch avila → 403 PLATFORM_ENTITLEMENT_DENIED | | |
| 6.4 capability no concedida → 403 | | |
| 6.5 restaurar → permitido | | |
| 6.6 control negativo Enabled=false | | |

### §7 Cierre
- [ ] Tokens vencidos/descartados; historial sin secretos.
- [ ] Kill switches en estado final acordado.
- [ ] Checkboxes de SMOKE_CHECKLIST.md marcados con referencia al runbook.
```

## 5. Qué se pudo verificar sin droplet

- Estado de los 4 PRs de F1 (todos merged, ver §1) y higiene del árbol (§2).
- `verify-admin-allowlist.sh` y la matriz local completa ya quedaron verdes en el PR #15
  (`docs/F0_13_RISKS_AND_LIMITATIONS.md` §Matriz); este PR no repite la matriz porque no cambia
  código ni configuración, sólo agrega este documento.
- El pendiente del test de DI del guard de Ávila con `Enabled=true` ya está registrado como
  riesgo 3 en `docs/F0_13_RISKS_AND_LIMITATIONS.md` y se cubre en stage con el paso 6.3.

## 6. Siguiente paso

Con P1–P9 resueltos, ejecutar el runbook en el droplet, completar §4 de este documento con la
corrida real (log sanitizado) y adjuntarla al PR de admisión de F1
(`docs/F1_STAGE_ADMISSION_CHECKLIST.md`).

## 7. Recordatorio de precondiciones (2026-12-29, PR #17)

- Las precondiciones **P1–P9** de §3 siguen bloqueando la ejecución en vivo del runbook: acceso
  SSH al droplet, `deploy/.env` real, stack sano, provisionamiento de tenant/capability/tokens,
  worker de Convenciones desplegado, imagen de Ávila y ventana coordinada para el kill switch
  global `*`. Este PR no cambia su estado.
- **Test pendiente de DI en `avila-erp`:** ~~ningún test resuelve `ICommandEntitlementGuard` desde
  el contenedor con `Enabled=true`~~ **RESUELTO (2026-12-29):** [avila-erp PR #53](https://github.com/acamposve/avila-erp/pull/53)
  agrega `tests/Avila.ProductionTests/CommandEntitlementGuardDiTests.cs` (3 pruebas): con
  `Enabled=true` el contenedor resuelve `PlatformCommandEntitlementGuard` (fail-closed, nunca el
  guard permisivo); con `Enabled=false` y sin configuración resuelve
  `DisabledCommandEntitlementGuard`. CI y CodeQL en verde en el PR. El paso 6.3 del runbook sigue
  siendo la verificación en stage. Ver `docs/F0_15_RISKS_AND_LIMITATIONS.md`.
