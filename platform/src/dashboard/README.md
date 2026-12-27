# Shell / Dashboard — MVP F0.1

Aplicación React + Vite + TypeScript servida por nginx en `/dashboard/`. Es un shell de
administración mínimo: **no lee bases de datos, no contiene lógica de dominio y no conoce
credenciales de base**.

## Qué muestra

- Salud y versión anónimas de la API (`/health`, `/version`).
- Listado de apps y tenants; los tenants incluyen sus mapeos `tenant_apps`.
- Toggles por feature del tenant seleccionado, con:
  - estado efectivo (`Permitido`/`Bloqueado`) y razón;
  - fuente (`effective`, `kill_switch`, `plan_entitlement`, `tenant_feature_flag`, etc.);
  - default de la definición, entitlement del plan, concesión del tenant;
  - override del flag y su vigencia;
  - kill switches activos.

## Autenticación temporal

El MVP usa un **operator token** `op1.*` con scope `platform.admin` (ADR-001). Se pega en el campo
de acceso y se mantiene sólo en la memoria de la pestaña. No se usa `localStorage`,
`sessionStorage`, IndexedDB ni cookies de JavaScript. El token no se incluye en el bundle.

Esto es un puente F0.1, no la autenticación definitiva. El target es OIDC propio con MFA y
sesiones revocables. El token de servicio de una app (`v1.*`) no sirve para el dashboard.

```bash
PLATFORM_OPERATOR_TOKEN_SECRET=... \
  python3 scripts/dev/mint-operator-token.py \
    --subject acamposve --scope platform.admin
```

El dashboard llama únicamente al Platform API y no tiene acceso directo a PostgreSQL. Las
escrituras de toggles usan `PUT /v1/admin/tenants/{id}/flags/{featureKey}` y generan un
`X-Correlation-ID`; el backend resuelve el tenant y la autorización, y persiste la auditoría.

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

- No hay login OIDC ni pantalla de sesión.
- No hay edición de planes, features, tenants ni mapeos desde la UI; esas operaciones existen en el
  API administrativo y se usarán en una fase posterior.
- No hay panel de auditoría ni soporte.
- No hay biblioteca de componentes (MUI) en este MVP; se usa CSS mínimo. La elección formal de UI
  queda para un ADR posterior.
- No se probó con navegadores reales ni con un dominio TLS; los tests cubren las funciones de
  formato y el build de producción.
