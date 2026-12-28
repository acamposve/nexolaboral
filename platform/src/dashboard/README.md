# Shell / Dashboard — MVP F0.2

Aplicación React + Vite + TypeScript servida por nginx en `/dashboard/`. Es un shell de
administración mínimo: **no lee bases de datos, no contiene lógica de dominio y no conoce
credenciales de base**.

## Qué permite

- Ver salud y versión anónimas de la API (`/health`, `/version`).
- Listar apps y tenants; ver los mapeos `tenant_apps` existentes.
- **Crear o actualizar un mapeo tenant ↔ app** con `PUT /v1/admin/tenants/{id}/apps/{appKey}`.
- Sobre el tenant seleccionado, por feature:
  - activar/desactivar la concesión del tenant;
  - forzar/cambiar el override del feature flag;
  - activar/desactivar el kill switch específico de la feature;
  - ver estado efectivo, razón, fuente, default, plan, concesión, override y vigencias.
- Toda mutación de concesión, flag o kill switch exige un **motivo** (1-500 caracteres); los
  controles se deshabilitan mientras el motivo está vacío.
- **Vista de auditoría** con filtros por tenant, correlación y vigencia del registro
  (`occurredAfter`/`occurredBefore`), mostrando actor, tenant, app, capability, tipo de cambio,
  motivo, correlación y before/after.
- Cada mutación genera un `Idempotency-Key` y un `X-Correlation-ID`. La UI muestra la correlación
  de la operación. La API marca un replay con `Idempotency-Replayed: true`; el dashboard no
  reutiliza claves entre acciones.

## Autenticación temporal

El MVP usa un **operator token** `op1.*`. Se pega en el campo de acceso y se mantiene sólo en la
memoria de la pestaña. No se usa `localStorage`, `sessionStorage`, IndexedDB ni cookies de
JavaScript. El token no se incluye en el bundle.

- Para administración se necesita `platform.admin`.
- Para la vista de auditoría se necesita además `platform.audit.read`.

```bash
PLATFORM_OPERATOR_TOKEN_SECRET=... \
  python3 scripts/dev/mint-operator-token.py \
    --subject acamposve --scope platform.admin --scope platform.audit.read
```

Esto sigue siendo un puente F0.2, no la autenticación definitiva. El target es OIDC propio con
BFF y cookie de sesión (ADR-001 y [docs/OIDC_SESSION_CONTRACT.md](../../docs/OIDC_SESSION_CONTRACT.md)).
El token de servicio de una app (`v1.*`) no sirve para el dashboard.

La API exige `Idempotency-Key` en las mutaciones. El dashboard la genera automáticamente; el campo
no se edita manualmente. Si la misma key se reutiliza con otro request, la API responde `409` y la
UI muestra el mensaje de colisión.

## Controles y API

| Acción | Endpoint |
|---|---|
| Listar tenants/apps/features | `GET /v1/admin/tenants`, `/apps`, `/tenants/{id}/features` |
| Crear/actualizar mapeo | `PUT /v1/admin/tenants/{id}/apps/{appKey}` |
| Concesión del tenant | `PUT /v1/admin/tenants/{id}/entitlements/{capabilityKey}` |
| Override de feature flag | `PUT /v1/admin/tenants/{id}/flags/{featureKey}` |
| Kill switch de feature | `PUT /v1/admin/kill-switches/{key}` |
| Consultar auditoría | `GET /v1/admin/changes?tenantId=&correlationId=&occurredAfter=&occurredBefore=` |

Los cambios usan `Idempotency-Key` y `X-Correlation-ID`. La autorización, la resolución de tenant,
la validación de motivos y la persistencia de auditoría viven en el backend; el dashboard no
duplica esas reglas.

## Desarrollo

```bash
cd src/dashboard
npm ci
npm run dev     # http://localhost:5173/dashboard/
npm test
npm run build
```

Vite proxea `/health`, `/version` y `/v1` a `http://127.0.0.1:5080`. En stage, Caddy sirve el
dashboard bajo `/dashboard/` y enruta el resto al Platform API.

## Límites

- No hay login OIDC/BFF todavía; el operator token se pierde al recargar la página.
- No hay alta/edición de tenants, planes, features ni entitlements de plan desde la UI.
- No hay panel de kill switches globales (`*` o por app) fuera del kill switch específico por
  feature.
- No hay edición de vigencias de concesiones/flags desde la UI; los toggles inician una vigencia
  nueva del lado del servidor.
- El mapeo no pide motivo; el audit registra actor y correlación, pero `reason` queda nulo.
- La vista de auditoría no tiene paginación por cursor; pide hasta 200 filas y muestra la
  correlación de la consulta.
- No hay biblioteca de componentes (MUI) en este MVP; se usa CSS mínimo. La elección formal de UI
  queda para un ADR posterior.
- Los tests de Vitest cubren formateo y construcción de filtros; el recorrido completo de UI se
  prueba con Chrome headless en la verificación del PR, no en CI.
