# Proveedor OIDC de la plataforma — primer corte

**Estado:** implementado en `platform-api`; BFF, sesiones de navegador, MFA, `account_links`,
client credentials y revocación de refresh siguen pendientes.
**Decisión:** [ADR-001](adr/ADR-001-identity-and-sessions.md). **Contrato:** [OIDC_SESSION_CONTRACT.md](OIDC_SESSION_CONTRACT.md).

## Alcance

El proveedor y el control plane comparten proceso y base de datos por ahora, pero conservan
contratos separados:

- ASP.NET Core Identity gestiona usuarios, contraseñas, roles, claims, logins y tokens de Identity;
- OpenIddict emite tokens y publica discovery/JWKS;
- las tablas viven en el esquema `platform` de `platform-postgres`;
- los endpoints existentes `/v1/entitlements/evaluate`, `/v1/admin/*`, `/v1/catalog/*` y los
  service tokens `v1.*` / operator tokens `op1.*` no cambian.

## Endpoints

| Uso | Rutas |
|---|---|
| Discovery | `GET /.well-known/openid-configuration` |
| JWKS | `GET /.well-known/jwks` y `GET /.well-known/jwks.json` |
| Authorization Code + PKCE | `GET/POST /connect/authorize` y `/oauth2/authorize` |
| Token | `POST /connect/token` y `/oauth2/token` |
| UserInfo | `GET /connect/userinfo` y `/oauth2/userinfo` |
| Logout / end session | `GET/POST /connect/logout` y `/oauth2/endsession` |
| Login del proveedor | `GET/POST /connect/login` |

Solo se habilitan Authorization Code + PKCE y Refresh Token. No hay implicit flow ni
resource-owner password grant.

## Clientes y scopes

Un cliente público de SPA se registra con `ClientType=public`, `ConsentType=systematic`,
`RedirectUris` exactas y, como mínimo:

```text
Permissions.Endpoints.Authorization, Token, EndSession
Permissions.GrantTypes.AuthorizationCode, RefreshToken
Permissions.ResponseTypes.Code
Permissions.Scopes.Email, Profile, Roles
Permissions.Prefixes.Scope + "offline_access"
```

El servidor registra los scopes `openid`, `profile`, `email`, `offline_access`, `roles`,
`platform.admin` y `platform.audit.read`. `platform.admin` solo se concede a usuarios con el rol
`platform_admin`; `platform.audit.read` se concede a `platform_admin` y `platform_auditor`.
El filtro se aplica al construir el principal, no confiando únicamente en la petición.

## Tokens y claims

| Token | TTL | Notas |
|---|---:|---|
| Access token | 10 min | JWT firmado; el cifrado está deshabilitado para que las apps lo validen vía JWKS |
| ID token | 10 min | Firmado; audiencia = `client_id` |
| Refresh token | 8 h | Opaco/cifrado y almacenado por OpenIddict |
| Authorization code | 5 min | Opaco/cifrado |

El access token incluye:

| Claim | Origen |
|---|---|
| `sub` | `platform.users.id` |
| `email`, `email_verified` | `platform.users.email` y `email_confirmed` |
| `name` | `platform.users.display_name` |
| `role` | roles de Identity (`platform_admin`, `platform_auditor`, …) |
| `tenant_id` | `platform.memberships` activas del usuario; una por cada tenant |
| `scope` | scopes concedidos por el cliente y filtrados por rol |
| `iss`, `aud`, `iat`, `exp`, `jti` | OpenIddict; `aud` es configurable y por defecto `platform-api` |

Los mismos claims de identidad se incluyen en el ID token. El endpoint UserInfo devuelve
`sub`, `email`, `email_verified`, `name`, `role` y `tenant_id` (único o array si hay varios).

## Configuración

| Clave | Uso |
|---|---|
| `Platform:Oidc:Issuer` | Issuer público absoluto. Si se omite, OpenIddict lo deriva de la request; en stage conviene fijarlo al host HTTPS real. |
| `Platform:Oidc:Audience` | Audiencia del access token; default `platform-api`. |
| `Platform:Oidc:KeyDirectory` | Directorio de los PEM de firma/cifrado. Si se omite, se usa `<DataProtection:KeyRingPath>/oidc`. |
| `DataProtection:KeyRingPath` | Key ring existente de cookies/DataProtection; también es el fallback del directorio OIDC. |

El proveedor solo se registra cuando existe `ConnectionStrings:PlatformAdmin`. En
`Development` sin base de datos el API sigue arrancando para `/health` y `/version`, pero los
endpoints OIDC no se montan.

## Claves de firma en stage

No hay claves ni secretos en el repositorio. En stage se reutiliza el volumen existente
`platform-api-keys`, montado en `/var/lib/nexolaboral-platform/keys` y configurado como
`DataProtection__KeyRingPath`. El proveedor usa por defecto:

```text
/var/lib/nexolaboral-platform/keys/oidc/signing.pem
/var/lib/nexolaboral-platform/keys/oidc/encryption.pem
```

Los archivos RSA se generan una sola vez si no existen, con permisos `0600`, y se recargan en
los reinicios. Si se pierde el volumen, cambian las claves y los tokens emitidos dejan de ser
válidos. La rotación de claves y el respaldo del volumen son trabajo operativo pendiente.

En entornos no-Development sin `Platform:Oidc:KeyDirectory` ni `DataProtection:KeyRingPath`
el API falla al arrancar.

## Base de datos y permisos

La migración [0007_identity_oidc.sql](../db/migrations/0007_identity_oidc.sql):

- agrega las columnas de Identity a `platform.users`;
- crea `platform.identity_*` para Identity y `platform.identity_applications`,
  `identity_authorizations`, `identity_scopes` e `identity_tokens` para OpenIddict;
- siembra los roles `platform_admin` y `platform_auditor`, sin usuarios ni contraseñas;
- concede DML a `platform_admin` sobre usuarios/tablas de identidad y solo `SELECT` sobre
  `platform.memberships` para el claim `tenant_id`.

Las tablas pertenecen al migrador; `platform_app` y `platform_auditor` no reciben grants
sobre identidad.

## Login y sesión del proveedor

`/connect/login` es una página mínima del proveedor. Usa ASP.NET Core Identity
(`SignInManager.PasswordSignInAsync`), bloqueo por intentos fallidos y cookie `HttpOnly`,
`SameSite=Lax`, `Secure` fuera de Development y prefijo `__Host-` en stage/producción.
La cookie solo sirve al flujo del proveedor; el BFF/sesión del dashboard no está implementado.

No hay página de consentimiento: el cliente de primera parte usa `systematic`.

## Fuera de este corte

- Bootstrap/invitación/gestión de usuarios y clientes por API o CLI (los tests usan
  `UserManager` y `IOpenIddictApplicationManager`).
- BFF, cookie de sesión `__Host-nl_session`, CSRF y `/auth/*`.
- MFA/TOTP, verificación de email y recuperación de contraseña.
- `platform.sessions`, `platform.account_links` y vinculación de cuentas de aplicaciones.
- Client credentials OIDC, revocación de refresh y rotación de claves.
- CORS para una SPA en otro origen.

## Pruebas

`scripts/test-integration.sh` aplica las migraciones y ejecuta, entre otros:

- discovery y JWKS;
- Authorization Code + PKCE con login por cookie;
- emisión de access/ID/refresh token;
- validación de la firma con las claves de JWKS y de `iss`/`aud`;
- claims `sub`, `email`, `role`, `tenant_id` y `scope`;
- UserInfo, refresh y logout.
