# ADR-001 — Identidad y sesión sobre PostgreSQL/OIDC propio

- **Estado:** Propuesto; requiere aprobación del propietario en el PR #2.
- **Fecha:** 2026-12-27
- **Decisores:** Alex Campos Velazquez (`@acamposve`)
- **Contexto relacionado:** CONSTITUTION.md §5, §6; ADR-003; auditoría de stage.

## Contexto

Las tres aplicaciones tienen modelos de identidad incompatibles:

- **Ávila ERP:** sesiones opacas propias, MFA TOTP, invitaciones, recuperación y varias
  membresías por usuario.
- **BP Laboral:** cookie de sesión, PBKDF2, bloqueo, trial, security stamp, un `TenantId` por
  usuario y email único global.
- **Convenciones:** Supabase Auth (GoTrue), JWT, perfiles y roles propios en PostgreSQL.

Convenciones usa además Supabase Storage y PostgreSQL de Supabase. La decisión de plataforma es
que **PostgreSQL sea la única base de datos y la plataforma de persistencia, identidad y
almacenamiento objetivo**, sin una dependencia activa nueva de Supabase. El shell necesita un punto
de identidad único y las aplicaciones necesitan conservar sus cuentas locales mientras migran.

## Decisión

### 1. Proveedor de identidad propio

La plataforma operará su propio **OpenID Connect Provider** en .NET, con PostgreSQL como único
almacén. No se usará Supabase Auth ni otro SaaS de identidad como autoridad de autenticación.

Implementación objetivo:

- **ASP.NET Core Identity** para usuarios, contraseñas (hash moderno, Argon2id o PBKDF2 con
  parámetros revisados), bloqueo, recuperación, verificación de email y MFA TOTP; las tablas
  viven en PostgreSQL.
- **OpenIddict** (o un proveedor OIDC equivalente aprobado por ADR posterior) para Authorization
  Code + PKCE, discovery, JWKS, refresh tokens y client credentials.
- El `sub` OIDC es el UUID estable de `platform.users.id`. El email es único sin distinguir
  mayúsculas y minúsculas.
- Los tokens de acceso son cortos (objetivo ≤ 15 minutos), firmados y verificables por JWKS. Los
  refresh tokens se almacenan hasheados, rotan y se revocan con la sesión. El logout del proveedor
  revoca la sesión del proveedor; las sesiones locales de las apps se invalidan por expiración,
  revocación o un mecanismo de back-channel que se definirá en la implementación.
- MFA TOTP es obligatorio para roles privilegiados y para acceso de soporte; incluye códigos de
  recuperación de un solo uso.
- No se crea ningún usuario semilla con contraseña por defecto. El primer administrador se
  aprovisiona con un flujo explícito y auditable, equivalente al bootstrap de Convenciones.

### 2. Vínculo con cuentas locales

La plataforma no copia contraseñas ni sesiones de las apps. El vínculo se modela con una tabla
objetivo:

```text
platform.account_links
  platform_user_id uuid
  app_id uuid
  local_user_ref text          -- UUID, bigint serializado o sub local
  status text                  -- active / suspended / revoked
  linked_at timestamptz
  linked_by uuid
  unique (app_id, local_user_ref)
```

Reglas:

- Un usuario completa el flujo OIDC de la plataforma y, si existe una cuenta local, se vincula
  mediante una pantalla de confirmación autenticada o una acción administrativa auditada.
- Un token de la plataforma no crea por sí solo un usuario local. Si no hay link activo, la app
  devuelve `403` y muestra el flujo de vinculación; no hay `auto-provisioning` silencioso.
- Los roles y permisos de dominio siguen siendo locales. La plataforma federada sólo aporta
  identidad, tenant y, cuando se implemente, membresía de plataforma.
- No se migran hashes de contraseñas desde Supabase Auth. Los usuarios afectados recibirán una
  invitación o un restablecimiento; las cuentas locales existentes permanecen hasta el link.

### 3. Autenticación servicio-a-servicio (F0)

El target es OAuth2 **client credentials** emitido por el mismo proveedor OIDC, con scopes por
aplicación y sin secretos compartidos de larga duración. Hasta que ese proveedor exista, F0 usa un
puente temporal explícito:

- Token `PlatformServiceToken v1`: HMAC-SHA256 sobre `v1.<payload-base64url>.<firma-base64url>`.
- Payload: `app`, `tid`, `iat`, `exp`, `jti`.
- El secreto se configura por aplicación; el `app` y el `tenant_id` se leen del token verificado.
  Nunca se aceptan desde el cuerpo, el query string o un header libre.
- Vida máxima de 15 minutos; el validador aplica skew de reloj y timeout.
- Es sólo para llamadas internas de backend a la plataforma. **No es autenticación de usuario
  final** y no debe exposerse a través del shell.

El puente está implementado en `ServiceTokenValidator`, `ServiceTokenIssuer` y
`ServiceTokenAuthenticationHandler`. Se retira o se sustituye por client credentials antes de
producción; su permanencia requiere una nueva decisión y rotación de secretos.

### 4. Límites de F0

F0 incluye:

- `platform.users` y `platform.memberships` en el DDL inicial, sin contraseñas ni tokens.
- El puente de service tokens y el endpoint de evaluación protegido.
- Denegación por defecto: ningún endpoint queda anónimo salvo salud y versión.

F0 **no** implementa: proveedor OIDC, endpoints de login/refresh/logout, contraseñas, MFA,
recuperación, claves JWKS, `account_links`, ni un emisor de tokens. La vinculación y el
`account_links` llegarán con la implementación de identidad.

## Consecuencias

- Se elimina la dependencia activa nueva de Supabase Auth y se mantiene una sola tecnología de
  persistencia: PostgreSQL.
- Convenciones no puede exportar hashes de Supabase Auth; la transición exige invitaciones o
  restablecimiento, con impacto en clientes.
- La operación gana control sobre sesiones, MFA y revocación, pero asume la carga de seguridad de
  un proveedor OIDC (rotación de claves, auditoría, hardening).
- El puente HMAC introduce secretos compartidos y no debe confundirse con la solución final.
- Las apps deben implementar el link de cuentas y, antes de retirar sus sesiones locales, aceptar
  tokens de la plataforma.

## Seguimiento

1. Migración de identidad y tablas auxiliares en PostgreSQL.
2. Implementación del proveedor OIDC y pruebas de PKCE, refresh exchange, revocación y MFA.
3. `platform.account_links` y flujo de vinculación/administración auditado.
4. Retiro del puente HMAC y de cualquier configuración heredada de Supabase.
5. Revisión legal de retención, privacidad y transferencias de datos.
