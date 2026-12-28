# F0.2 — Endurecimiento administrativo, UI de edición y contrato OIDC

**Fecha:** 2026-12-27
**Rama:** `feat/f0-2-admin-ui-audit-and-auth-hardening` (PR #4)
**Alcance:** follow-up de F0.1; no autoriza producción, datos reales ni integración con las apps.

---

## 1. Resumen

F0.2 agrega:

- `Idempotency-Key` obligatoria en todas las mutaciones `/v1/admin`, con replay de la respuesta
  original, conflicto `409` para la misma clave con otro request y una tabla operativa
  `platform.idempotency_keys` con TTL de 24 horas;
- validación estricta de `X-Correlation-ID`: ausente se genera; valor inválido o múltiple se
  rechaza con `400 invalid_correlation_id`;
- motivos obligatorios para entitlement de plan, entitlement de tenant, feature flag y kill switch;
- filtros `occurredAfter`/`occurredBefore` en la auditoría;
- dashboard con alta/actualización de mapeos `tenant_apps`, toggles de concesión/flag/kill switch con
  motivo y vista de auditoría filtrable por tenant, correlación y vigencia;
- contrato técnico de OIDC/sesión (BFF, cookie, MFA, refresh rotado, CSRF) y plan de reemplazo
  gradual de `op1.*`/`v1.*`, sin implementar todavía el proveedor OIDC;
- pruebas de integración para idempotencia, concurrencia, correlación inválida, accesos no
  autorizados y roles de base.

No se tocaron los repositorios de Ávila, BP Laboral ni Convenciones. No se agregó Supabase. El
tenant y la app siguen resolviéndose en el servidor y la denegación por defecto se mantiene.

## 2. Verificado y ejecutado

| Verificación | Resultado |
|---|---|
| `dotnet build NexoLaboral.slnx -c Release` | Correcto, 0 warnings, 0 errores |
| Unit tests | **30** pasaron |
| Integration tests HTTP contra PostgreSQL 18 | **14** pasaron |
| Dashboard `npm run build` | Correcto |
| Dashboard `npm test` (Vitest) | **5** pasaron (format + audit query) |
| `dotnet format --verify-no-changes` | Sin cambios pendientes |
| Migraciones 0001–0005 desde cero | Aplicadas; seed: 4 países, 4 monedas, 24 estados, 36 municipios |
| `scripts/test-integration.sh` | Contenedor PostgreSQL 18 nuevo, roles y tests en verde |
| `docker compose config` | Válido |
| Build de `platform-api` y `platform-dashboard` | Correcto |
| Stack Compose con Postgres + API + dashboard + Caddy | Arrancó; `/health`, `/dashboard/` y assets responden |
| Operación administrativa real vía Caddy | Mapeo, toggles, correlación, idempotencia y auditoría |
| Browser E2E con Chrome headless | Mapeo, suspensión/activación de concesión, flag OFF/ON, kill switch ON/OFF, motivo obligatorio, auditoría por tenant/correlación y ventana de vigencia; sin errores de consola/red |
| OpenAPI | Validado con `openapi-spec-validator` (22 paths, 32 schemas) |
| CI de GitHub Actions | 5 jobs en verde en el run `52195538759` (commit funcional `abd1e5c`) |

El E2E se ejecutó manualmente contra el compose local, con un operator token real emitido por
`scripts/dev/mint-operator-token.py`, el seed sintético de `db/dev/` y datos de prueba. No quedó
como test de CI para no incorporar Chrome/Playwright al pipeline en esta fase.

## 3. No probado ni ejecutado

| Área | Estado |
|---|---|
| Proveedor OIDC, BFF, login, logout, callback, discovery/JWKS | **No implementado**; sólo contrato en [OIDC_SESSION_CONTRACT.md](OIDC_SESSION_CONTRACT.md) |
| Cookie de sesión, CSRF de sesión, MFA, refresh rotado y revocación por usuario | **No implementados**; el operator token sigue activo |
| Retiro de `op1.*` o `v1.*` | **No iniciado**; plan de fases documentado |
| Rate limiting, lockout y revocación de operator tokens | **No implementados** |
| Limpieza programada de claves de idempotencia vencidas | **No**; limpieza perezosa al reutilizar la misma clave |
| Idempotencia de lecturas o endpoints públicos | **No**; sólo mutaciones `/v1/admin` |
| Caché de respuestas de error en idempotencia | **No**; los errores no se almacenan y se pueden reintentar |
| UI de alta/edición de tenants, planes, features y entitlements de plan | **No implementada**; existe API |
| Edición de vigencias de concesiones/flags desde la UI | **No implementada**; los toggles inician una vigencia nueva |
| Panel de kill switches globales (`*` o por app) fuera del kill switch por feature | **No implementado** |
| Motivo obligatorio para mapeos `tenant_apps` | **No**; el audit de mapeo deja `reason` nulo |
| Paginación por cursor/exportación de auditoría | **No**; la UI pide hasta 200 filas |
| Cobertura de navegadores, accesibilidad y revisión visual completa | **No ejecutada** más allá de Chrome headless, build y Vitest |
| TLS con dominio real | **No probado**; el compose se probó en HTTP `:80` |
| Backup/restore, HA, capacidad, carga y SLO | **No ejecutado** |
| Migración de datos reales/Supabase | **No ejecutada** |
| RLS de BP Laboral y multi-company de Convenciones | **No ejecutado** |
| Integración de las apps con el control plane | **No ejecutada** |
| Datos reales, PII o credenciales de clientes | **No utilizados** |

## 4. Idempotencia y correlación: modelo

- Tabla: `platform.idempotency_keys` (migración `0005_admin_idempotency.sql`).
- Scope: `(operation, actor_subject, idempotency_key)`. La operación es un identificador estable del
  caso de uso; el `request_hash` SHA-256 cubre operación, path parameters y body tipado.
- Misma clave + mismo hash: devuelve el status, body y `X-Correlation-ID` originales, con
  `Idempotency-Replayed: true`. No vuelve a ejecutar la mutación ni a insertar auditoría.
- Misma clave + hash distinto: `409 idempotency_key_conflict`, sin mutación.
- La búsqueda, la mutación, la auditoría y la fila de idempotencia comparten la misma transacción.
  Un advisory lock transaccional serializa reintentos concurrentes; la prueba de integración
  dispara dos requests simultáneos y verifica un alta, un replay y ninguna fila duplicada.
- TTL fijo de 24 horas. Al reutilizar una clave vencida se elimina el registro viejo y se procesa
  de nuevo. La limpieza no es un job programado.
- Sólo `platform_admin` tiene DML sobre la tabla. `platform_app`, `platform_auditor` y
  `platform_audit_writer` no acceden. No es audit log; la auditoría append-only sigue siendo
  `platform.entitlement_changes`.
- `X-Correlation-ID`: un único valor de 1-128 caracteres `[A-Za-z0-9._:-]`. Ausente se genera;
  presente e inválido o múltiple devuelve `400 invalid_correlation_id` y un correlation generado en
  la respuesta.
- `Idempotency-Key`: obligatoria, mismo formato; ausente `400 idempotency_key_required`, inválida
  `400 idempotency_key_invalid`.

## 5. Dashboard F0.2

- **Mapeos:** formulario de alta/actualización con tenant, app, `external_tenant_ref` y estado. El
  formulario se prefija con el mapeo existente; al guardar recarga tenants/features.
- **Toggles:** concesión de tenant (active/suspended), override de flag ON/OFF y kill switch
  específico de la feature ON/OFF. Todos envían `Idempotency-Key`, `X-Correlation-ID` y un motivo
  no vacío de 1-500 caracteres. Los botones se deshabilitan sin motivo.
- **Auditoría:** consulta por tenant, correlación y rango `occurredAfter`/`occurredBefore` local
  convertido a UTC. Muestra before/after, actor, cambio, motivo y correlación.
- **Sesión:** sólo memoria de la pestaña; no `localStorage`, no cookies de JavaScript. El token
  debe incluir `platform.admin`; la auditoría exige además `platform.audit.read`.
- No hay acceso directo a PostgreSQL desde el dashboard.

## 6. Riesgos residuales

| Riesgo | Impacto | Mitigación actual / siguiente |
|---|---|---|
| Robo de operator token admin | Cambios en cualquier tenant hasta expiración | TTL corto, token en memoria; OIDC/BFF + MFA + revocación pendientes |
| Operator token cross-tenant | Un operador comprometido afecta a todos los tenants | Scope único de plataforma; auditar; futuro scope por tenant |
| Claves de idempotencia en el navegador | Si se reutiliza una clave con otro request: 409; si se pierde la respuesta y se reintenta con clave nueva: posible duplicado | La UI genera una clave nueva por acción; no hay reintento automático. Guardar la clave por operación y reintentar con la misma queda pendiente |
| Respuesta de idempotencia almacena datos del tenant | Retención de datos operativos en PostgreSQL | Sólo `platform_admin`; TTL 24 h; limpieza programada y política de retención pendientes |
| Correlación estricta | Clientes que antes enviaban valores inválidos ahora reciben 400 | Documentado; el dashboard genera UUID; revisar clientes externos antes de producción |
| Motivos obligatorios en toggles | Automatizaciones deben enviar `reason` | Contrato OpenAPI y pruebas; errores `reason_required`/`reason_invalid` |
| Mapeos sin motivo | Menor trazabilidad semántica | Auditoría con actor y correlación; evaluar motivo obligatorio para mapeos en F0.3 |
| Contrato OIDC sin implementar | Deriva entre diseño y código, falsa sensación de seguridad | Contrato marcado como propuesto; invariantes y fases; implementación con ADR y pruebas |
| Sesión BFF futura con cookie | CSRF si se implementa mal | Contrato exige `HttpOnly`/`Secure`/`SameSite=Lax` + `X-CSRF-Token` + Origin/Sec-Fetch-Site |
| Sin rate limiting | Fuerza bruta/abuso de tokens y login | Pendiente en gateway/API; el borde sólo aplica cabeceras |
| Sin limpieza de idempotencia | Crecimiento de `idempotency_keys` | TTL 24 h; job programado pendiente; monitorear tamaño |
| Sin actor OIDC | `actor_user_id` sigue nulo | `actor_subject` temporal; Fase 1 OIDC lo puebla |
| Sin rate limiting/revocación de operator token | Token válido hasta expirar | TTL ≤15 min; OIDC y revocación en fases siguientes |
| Login/UI sin pruebas de accesibilidad ni multi-navegador | Deuda de UX | Chrome headless + Vitest; ampliar en fase de UI |
| Stack local probado en HTTP | No valida TLS real | Caddy preparado; falta host/dominio y certificados en stage real |
| Stage con migrador bootstrap superusuario | Mayor impacto si se compromete | Fuera de runtime; separar owner/migrador en producción |

## 7. Condiciones para la siguiente fase

1. Aprobar F0.2 y el contrato OIDC/sesión.
2. Implementar Fase 1: Identity/OpenIddict, BFF, cookie de sesión, MFA, CSRF y revocación;
   convivir con `op1.*` hasta paridad.
3. Añadir rate limiting, limpieza programada de idempotencia y reintento con la misma clave desde
   el dashboard.
4. Implementar UI de tenants/planes/features/entitlements de plan y edición de vigencias;
   evaluar motivo obligatorio también para mapeos.
5. Implementar Fase 2 de client credentials por app y luego Fase 3 de retiro de HMAC.
6. RLS de BP Laboral, decisión multi-company de Convenciones y migración de Supabase.
7. Backup/restore, TLS real, observabilidad y prueba de carga antes de producción.
8. Revisar y aprobar el PR #4; **no se ha mergeado ni aprobado por el agente**.
