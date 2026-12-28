# ADR-003 — Contrato de entitlements, feature flags y kill switches

- **Estado:** Aceptado (mergeado en el PR #2); implementación administrativa F0.1 en el PR #3; endurecimiento F0.2 en el PR #4.
- **Fecha:** 2026-12-27
- **Decisores:** Alex Campos Velazquez (`@acamposve`)
- **Contexto relacionado:** CONSTITUTION.md §6; ADR-001; ADR-002; OpenAPI v1.

## Contexto

Cada aplicación implementa hoy un mecanismo distinto:

- **Ávila ERP:** tabla `platform.feature_flags` por tenant y un servicio sin endpoints ni
  enforcement en comandos.
- **BP Laboral:** variables de entorno `Features:*`; el arranque desplegado rechaza cualquier
  flag habilitado.
- **Convenciones:** `Worker__Enabled` global, cuotas por empresa y presupuestos de IA.

El Dashboard necesita una fuente común de planes, entitlements, flags y kill switches. El
enforcement no puede ser visual ni confiar en que el cliente respete un estado. La plataforma
debe ser la fuente de verdad y cada aplicación debe poder verificar la decisión en su backend.

## Decisión

### 1. Conceptos y reglas

| Concepto | Fuente | Pregunta |
|---|---|---|
| **Entitlement de plan** | `platform.plan_entitlements` | ¿El plan incluye esta capacidad? Es el techo comercial |
| **Entitlement de tenant** | `platform.tenant_entitlements` | ¿Este tenant tiene una concesión explícita y vigente dentro del plan? |
| **Feature definition** | `platform.feature_definitions` | ¿Existe la capacidad y cuál es su valor por defecto? |
| **Feature flag de tenant** | `platform.tenant_feature_flags` | ¿La capacidad está operativa para este tenant? |
| **Kill switch** | `platform.global_kill_switches` | ¿Debe apagarse ahora, por encima de todo? |

Una capacidad sólo es operativa si **todas** las condiciones siguientes se cumplen:

1. No hay un kill switch activo para `*`, para la app o para la capability.
2. El tenant está `active`.
3. El tenant tiene un plan y el plan incluye la capability (`plan_entitlements`).
4. Existe una concesión de tenant (`tenant_entitlements`) en estado `active`, ya efectiva y no
   expirada.
5. Existe una definición de feature para la capability (`feature_definitions`).
6. El feature está habilitado por su default o por un override de tenant vigente.
7. Si no se puede evaluar toda la cadena, se deniega.

Consecuencias de este modelo:

- **El plan es el techo.** Un `tenant_entitlement` no puede conceder una capability que el plan no
  incluye. El aprovisionamiento debe crear la concesión del tenant; la ausencia de fila es
  denegación, no un fallback al plan.
- **La capability necesita una feature definition.** Un key no registrado se deniega; no hay
  "default permitido".
- **El override sólo vale dentro de su ventana.** Un override expirado o futuro se ignora y se usa
  el default de la definición. Para una concesión de tenant, en cambio, la expiración deniega
  (fail closed).
- **El kill switch gana.** Su key puede ser `*` (global), una clave de app o una capability. Un
  kill switch no puede ser compensado por un override.
- **El estado del tenant manda.** Un tenant suspendido, en cierre o cerrado no puede ejercer
  capacidades. La lectura/exportación de soporte se diseñará como flujo separado y auditado.

### 2. Datos

Tablas del control plane definidas en `db/migrations/0001_control_plane.sql`:

```text
platform.plans
platform.plan_entitlements        (plan_code, capability_key)
platform.feature_definitions      (key, app_id, default_enabled, ...)
platform.tenant_entitlements      (tenant_id, capability_key, status, effective_from, expires_at, source, ...)
platform.tenant_feature_flags     (tenant_id, feature_key, enabled, effective_from, expires_at, ...)
platform.global_kill_switches     (key, enabled, reason, updated_by, ...)
platform.entitlement_changes      (append-only)
```

Reglas de integridad:

- `plan_entitlements.capability_key`, `tenant_entitlements.capability_key` y
  `tenant_feature_flags.feature_key` referencian `feature_definitions.key`.
- Un tenant tiene a lo sumo una concesión vigente por capability y un override por feature
  (índices únicos).
- `expires_at` debe ser posterior a `effective_from` cuando existe.
- Las tablas tenant-scoped del control plane tienen RLS forzada; el API fija
  `app.tenant_id` localmente en la transacción.

### 3. Contrato HTTP

`POST /v1/entitlements/evaluate`

- Autenticación: service token; el `app` y el `tenant_id` se toman del token verificado y no del
  cuerpo.
- Request: `{ "capabilities": ["avila.sales.invoice.issue", ...] }` (1 a 100 keys, sin vacíos).
- Respuesta: una decisión por capability, con `allowed` y un `reason` estable:
  `allowed`, `kill_switch_active`, `tenant_not_active`, `plan_missing`,
  `plan_entitlement_missing`, `tenant_entitlement_missing`, `tenant_entitlement_inactive`,
  `feature_definition_missing`, `feature_disabled`, `evaluation_fact_missing`.
- `400` si el request es inválido; `401` si el token falta o es inválido; `403` si el tenant no
  existe o la app no está mapeada; `503` si la base no está disponible. La evaluación no "aprueba
  por defecto" ante una base caída.
- El contrato exacto está en [docs/openapi/platform-api.v1.yaml](../openapi/platform-api.v1.yaml).

### 4. Enforcement

- **Gateway/borde:** puede rechazar temprano rutas de módulos deshabilitados. Es una optimización
  y una defensa adicional; nunca la única comprobación.
- **Backend de cada app:** middleware/filtro por request y comprobación explícita en comandos,
  jobs y consumidores. Debe fallar cerrado si no puede resolver el estado. El payload de trabajo
  incluye tenant/app y se reevalúa al iniciar.
- **Dashboard:** escribe intención a través del Platform API y muestra el estado efectivo y su
  fuente. No decide la autorización.
- **Caché:** objetivo ≤ 60 s y clave por tenant/app/capability. Un kill switch crítico debe
  invalidar o saltar la caché. Si la plataforma no responde, no se conceden capacidades nuevas.
- **No UI-only:** ocultar un botón o una ruta en el SPA no es un control.

F0 implementa únicamente el endpoint de evaluación y su lógica. El gateway, el middleware de las
apps, la caché y los clientes de servicio quedan para la integración de cada fase.

### 5. Administración y auditoría

- F0.1 implementa el API administrativo bajo `/v1/admin` protegido por un operator token con scope
  `platform.admin`: planes, features, tenants, mapeos, entitlements del plan y del tenant, flags y
  kill switches. Los cambios exigen `X-Correlation-ID` y se auditorean.
- `platform.entitlement_changes` es el registro append-only; un trigger rechaza `UPDATE`, `DELETE`
  y `TRUNCATE`. El writer inserta en la misma transacción que el cambio, con `actor_subject`,
  `correlation_id`, `before_state` y `after_state`. El rol `platform_audit_writer` sólo tiene
  `INSERT`; la lectura usa `platform_auditor`.
- Las evaluaciones son de lectura y no generan filas de `entitlement_changes`. Sólo los cambios
  administrativos de F0.1 se auditan.
- Toda acción administrativa registra actor temporal, tenant, app, capability, antes/después,
  motivo y correlación. No se aceptan ediciones manuales de tablas en producción salvo un
  break-glass documentado y auditado.
- El detalle de los roles y conexiones de base está en [docs/DB_ROLES.md](../DB_ROLES.md).

### 6. Failure modes

| Situación | Resultado |
|---|---|
| Token ausente o firma inválida | `401` |
| Token válido pero tenant inexistente | `403` |
| Token válido pero app/tenant sin mapeo activo | `403` |
| Base ausente, inaccesible o migración no aplicada | `503` en readiness/evaluación |
| Capability sin definición, plan, concesión o flag | Decisión `allowed=false` con razón |
| Kill switch activo | Decisión `allowed=false`, `kill_switch_active` |
| Tenant no activo | Decisión `allowed=false`, `tenant_not_active` |

### 7. Límites de F0 / F0.1 / F0.2

- El API administrativo de F0.2 ya tiene idempotencia transaccional y motivos obligatorios en los
  toggles, pero sigue sin rate limiting ni revocación de operator tokens.
- No hay caché ni invalidación; cada evaluación consulta PostgreSQL.
- No hay gateway ni middleware de enforcement en las apps.
- No hay permiso de evaluación granular por usuario; la autenticación de servicio y de operador es
  un puente temporal.
- La auditoría de F0.1 cubre cambios administrativos, no evaluaciones ni lecturas. No hay todavía
  un actor OIDC (`actor_user_id` queda nulo).

## Addendum F0.2 — Idempotencia, correlación estricta y auditoría filtrable (PR #4)

- Todas las mutaciones `/v1/admin` exigen `Idempotency-Key`. La clave se scopea a
  `(operation, actor_subject, key)` y se guarda en `platform.idempotency_keys` en la misma
  transacción que la configuración y la auditoría. Mismo hash de request reproduce la respuesta
  original (`Idempotency-Replayed: true`, correlation original); hash distinto devuelve
  `409 idempotency_key_conflict`.
- `X-Correlation-ID` ausente se genera; un valor presente inválido (o múltiple) se rechaza con
  `400 invalid_correlation_id` en vez de reemplazarse silenciosamente.
- Los toggles de entitlement de plan, entitlement de tenant, feature flag y kill switch exigen un
  `reason` no vacío de hasta 500 caracteres; se persiste en la auditoría.
- `GET /v1/admin/changes` admite `occurredAfter`/`occurredBefore` (límite inferior inclusivo,
  superior exclusivo) además de tenant, app, correlación y `limit`. La ventana inválida se rechaza
  con 400.
- La tabla de idempotencia es operativa, no append-only; sólo `platform_admin` tiene DML. La
  auditoría sigue siendo append-only y con roles separados. Detalle en
  [docs/DB_ROLES.md](../DB_ROLES.md).
- Evidencia y pendientes en
  [docs/F0_2_RISKS_AND_LIMITATIONS.md](../F0_2_RISKS_AND_LIMITATIONS.md).

## Consecuencias

- El Dashboard tendrá una fuente de verdad única y el backend podrá comprobar cada decisión.
- El aprovisionamiento es más explícito: un tenant necesita plan, concesiones, definiciones y
  flags. Un error de provisioning deniega, no concede.
- Los overrides y las vigencias agregan complejidad de soporte; deben mostrarse con claridad en el
  Dashboard.
- La disponibilidad de la plataforma se vuelve parte del camino crítico de las apps. La caché y los
  kill switches de emergencia son indispensables antes de producción.
- El puente HMAC de ADR-001 es el único mecanismo de autenticación de llamadas en F0; su
  reemplazo por client credentials OIDC está pendiente.

## Seguimiento

1. API administrativa con permiso, auditoría y validación de no auto-aprobación.
2. Gateway con resolución de tenant y rechazo temprano.
3. Middleware y caché en cada app, con invalidación de kill switches.
4. Pruebas de contrato y de fallo cerrado por app.
5. Materialización de entitlements al asignar un plan y operación de renovaciones/expiración.
