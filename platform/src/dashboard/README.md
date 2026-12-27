# Shell / Dashboard (F0 placeholder)

Esta carpeta reserva el lugar del shell y del dashboard. **No hay implementación de UI en F0.**
La decisión de stack y las pantallas se trabajarán en una fase posterior; lo que sigue es el
contrato que el shell deberá respetar.

## Frontera

- El shell gestiona tenants, mapeo de apps, planes, entitlements, flags, kill switches, salud y
  auditoría. No edita datos de dominio.
- Las apps se abren como aplicaciones federadas; el shell no replica sus reglas de negocio ni
  almacena sus documentos.
- El shell no lee bases de apps. Su única vía es el Platform API y los endpoints públicos de cada
  app.
- El Dashboard escribe intención; no puede decidir autorización. Toda capacidad se evalúa en el
  backend/gateway y en el backend de la app.

## Autenticación

- El objetivo es OIDC propio del proveedor de la plataforma (ADR-001), con MFA para roles
  privilegiados y sesión revocable.
- No se usan Supabase Auth ni tokens en `localStorage`. La cookie de sesión del shell es
  `HttpOnly`, `Secure` y con `SameSite` adecuado.
- Hasta que exista OIDC, no hay UI de administración funcional. El F0 sólo expone endpoints de
  lectura y un service token para apps.

## Pantallas previstas

| Pantalla | Fuente | Estado F0 |
|---|---|---|
| Tenants y estado | `platform.tenants` vía API | Pendiente |
| Apps y mapeo tenant↔app | `platform.tenant_apps` | Pendiente |
| Planes y entitlements | `platform.plans` / `tenant_entitlements` | Pendiente |
| Feature flags y kill switches | `platform.tenant_feature_flags` / `global_kill_switches` | Pendiente |
| Auditoría de cambios | `platform.entitlement_changes` | Pendiente |
| Salud y versión | `/health`, `/health/ready`, `/version` | Contrato disponible en F0 |
| Soporte y acceso temporal | ADR pendiente | Pendiente |

## Reglas de UI

- Default deny: una capacidad no se muestra como disponible si el estado efectivo del servidor no
  lo confirma.
- Mostrar la fuente del estado (plan, concesión, flag, kill switch) y no sólo un switch.
- Las acciones de cambio requieren permiso, motivo y auditoría; no se edita JSON directamente.
- No se usa Tailwind; el stack objetivo de las apps es React + Vite + MUI. La elección formal
  del shell requiere un ADR de interfaz.
- El shell no debe presentar el service token HMAC de F0. Ese token es sólo para backends.

## Criterio de salida para implementar

1. ADR-001 aprobado y proveedor OIDC disponible.
2. API administrativa de entitlements/flags con auditoría.
3. Contrato de sesión y tenant resuelto en servidor.
4. Pruebas de UI, accesibilidad y CSP.
