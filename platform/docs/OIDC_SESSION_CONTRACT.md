# Contrato técnico OIDC y sesión (ADR-001) — F0.2

**Estado:** contrato propuesto; transporte OIDC implementado en un primer corte (ver
[OIDC_PROVIDER.md](OIDC_PROVIDER.md)). BFF/sesión de navegador, MFA, account links, client
credentials y revocación siguen pendientes.
**Alcance:** identidad de usuarios de plataforma (operadores, auditores y, más adelante, miembros
de tenant). No define la identidad local de Ávila, BP Laboral o Convenciones.
**Relación:** ADR-001, ADR-002, ADR-003, [DB_ROLES.md](DB_ROLES.md).

> Mientras este contrato no se implemente, los controles vigentes **no cambian**: `/v1/admin`
> sigue exigiendo operator token `op1.*` con scope; la evaluación de apps sigue exigiendo service
> token `v1.*`; el tenant se resuelve en el servidor; la denegación por defecto y la separación de
> roles PostgreSQL se mantienen. Este documento no autoriza a aceptar cookies, JWT o tokens de
> proveedor externo en la API antes de que exista la implementación y sus pruebas.

---

## 1. Problema y decisión

Los puentes HMAC `v1.*` (service tokens) y `op1.*` (operator tokens) fueron una herramienta de
fundación. Tienen dos límites estructurales:

1. No representan una identidad de usuario final, no tienen sesión, MFA ni revocación por usuario.
2. Dependen de secretos compartidos de larga duración y de un emisor fuera de la plataforma.

El target de ADR-001 es un **OpenID Connect Provider propio** sobre PostgreSQL, con
ASP.NET Core Identity y OpenIddict (o un proveedor OIDC equivalente aprobado por ADR posterior).
El dashboard no debe convertirse en un SPA que guarde tokens de acceso en el navegador. El patrón
elegido es **Backend-for-Frontend (BFF)**:

- el navegador sólo conserva una cookie de sesión opaca, `HttpOnly`, `Secure` y `SameSite=Lax`;
- los tokens OIDC (access, ID y refresh) y el secreto del cliente viven en el servidor;
- el dashboard llama al Platform API en el mismo origen; el API los presenta como principal de
  sesión, no como bearer token.

## 2. Componentes

```text
Browser (dashboard shell)
   │  cookie de sesión + X-CSRF-Token
   ▼
Platform API / BFF (/auth/*, /v1/*)
   │  Authorization Code + PKCE; client secret server-side
   ▼
OIDC Provider (/.well-known/*, /oauth2/*)  ── PostgreSQL
   │
   └─ ASP.NET Core Identity + OpenIddict (o equivalente aprobado)
```

El proveedor OIDC y el BFF pueden compartir proceso en la primera implementación, pero deben
mantener contratos y límites separados: el proveedor emite y valida tokens; el BFF crea y revoca
sesiones de navegador. Ninguno usa Supabase Auth.

## 3. Endpoints y metadatos

El issuer es configurable (`Platform:Oidc:Issuer`) y en producción debe ser un host HTTPS propio.

| Ruta | Uso |
|---|---|
| `GET /.well-known/openid-configuration` | Discovery OIDC |
| `GET /.well-known/jwks.json` | Claves públicas de firma |
| `GET /oauth2/authorize` | Authorization Code + PKCE |
| `POST /oauth2/token` | Código, refresh y client credentials |
| `GET /oauth2/userinfo` | Claims básicos del usuario autenticado |
| `GET /oauth2/introspect` | Introspección para clientes confidenciales, si se habilita |
| `POST /oauth2/revoke` | Revocación de refresh/access token |
| `GET /oauth2/endsession` | Logout del proveedor |
| `GET /auth/login` | Inicio del flujo BFF; redirige al proveedor |
| `GET /auth/callback` | Callback Authorization Code + PKCE; crea sesión y cookie |
| `POST /auth/logout` | Revoca la sesión BFF y limpia la cookie |
| `GET /auth/session` | Devuelve usuario, scopes, tenants disponibles, expiración y CSRF token |

## 4. Clientes y scopes

### 4.1 Cliente BFF

- **Tipo:** confidencial, Authorization Code + PKCE.
- **Redirect URI:** `https://<host>/auth/callback` (exacta, sin wildcards).
- **Scopes:** `openid`, `profile`, `email`, `platform.admin`, `platform.audit.read`,
  `offline_access` según el rol. Los scopes privilegiados se conceden por rol del usuario y
  consentimiento; el cliente no puede autoconcedérselos.
- **Secreto:** rotatable, almacenado en el gestor de secretos, nunca en el repositorio.
- **Sin:** implicit flow, resource owner password credentials, tokens en localStorage,
  `response_type=token`.

### 4.2 Clientes de automatización y de aplicaciones

- **Automatización administrativa:** cliente confidencial con client credentials y scope
  `platform.admin` (o un scope más acotado). Debe estar asociado a una cuenta de servicio
  auditable y tratarse como credencial de máximo privilegio.
- **Aplicaciones:** en la fase de reemplazo de `v1.*`, clientes confidenciales con client
  credentials y scopes por capacidad. El tenant se obtiene de una fuente verificada del token o
  de una emisión con contexto de tenant; **nunca** del cuerpo de la solicitud.
- **Prohibido:** que una app reciba el `client_secret` de otra o el secreto del BFF.

### 4.3 Roles y claims

| Concepto | Fuente | Regla |
|---|---|---|
| `sub` | `platform.users.id` | UUID estable; no se reutiliza ni se cambia por email |
| `email` | `platform.users.email` | Único case-insensitive; `email_verified` sólo si se verificó |
| `sid` | sesión BFF | Identifica la sesión revocable; no se usa como tenant |
| `scope` | Consentimiento/roles | `platform.admin` y `platform.audit.read` siguen siendo privilegios de plataforma |
| `tenant_id` | `platform.memberships`/contexto verificado | El servidor lo resuelve; nunca se acepta del cuerpo/query/header libre |
| `actor_user_id` | `sub` de la sesión OIDC | La auditoría lo puebla al reemplazar el actor temporal `actor_subject` |

Los roles de dominio de cada app siguen siendo locales. La plataforma federa identidad, tenant y
membresía; no concede permisos de negocio de Ávila, BP Laboral o Convenciones.

## 5. Tokens y sesiones

### 5.1 Tokens OIDC

- **Access token:** JWT firmado (RS256/ES256), audiencia del Platform API, TTL ≤ 10 minutos.
  Incluye `iss`, `sub`, `aud`, `iat`, `exp`, `jti`, `scope`, `sid` y, cuando aplique, `tenant_id`
  y roles de plataforma.
- **ID token:** TTL ≤ 10 minutos; claims estándar; no es una credencial de autorización para la
  API.
- **Refresh token:** opaco, almacenado hasheado, rotado en cada uso, con detección de reutilización
  y binding a cliente/sesión. TTL absoluto máximo 8 horas para operadores; se revoca con la
  sesión. Suspensión o revocación de usuario invalida refresh y sesiones.
- **Claves:** rotación programada y `kid`; la API obtiene la clave pública por JWKS con caché y
  reintento. El proveedor nunca acepta tokens firmados con claves retiradas.
- **MFA:** obligatorio para `platform.admin` y `platform.audit.read`; TOTP y códigos de
  recuperación de un solo uso. La sesión debe registrar el método y el nivel de autenticación para
  permitir step-up en operaciones sensibles.

### 5.2 Sesión BFF

- Cookie de nombre `__Host-nl_session` en producción. **No** debe tener `Domain`; `Path=/`;
  `Secure`; `HttpOnly`; `SameSite=Lax`. En `Development` puede omitirse el prefijo `__Host-` y
  `Secure` sólo para HTTPS local; nunca en stage/producción.
- El valor de la cookie es un identificador opaco de sesión; no contiene claims ni tokens. La
  sesión se persiste en PostgreSQL y se puede revocar. El valor se guarda hasheado (o protegido
  con DataProtection y un identificador de sesión aleatorio); el contenido de la cookie no es
  autoritativo.
- La sesión guarda `user_id`, `client_id`, `created_at`, `last_seen_at`, `expires_at`,
  `revoked_at`, `revoked_reason`, `mfa_level`, `ip_hash` y `user_agent_hash` (hashes, no PII
  cruda). La sesión expira por inactividad (30 minutos) y por límite absoluto (12 horas); para
  privilegiados puede ser más corto.
- Los access/refresh tokens se asocian a la sesión y se renuevan desde el servidor. El navegador
  no los ve.
- **CSRF:** toda mutación autenticada por cookie exige `X-CSRF-Token` (doble submit o
  antiforgery de ASP.NET Core), además de `SameSite=Lax` y, cuando el navegador lo envíe,
  validación de `Origin`/`Sec-Fetch-Site`. Las lecturas no mutan estado. El token se obtiene en
  `/auth/session` y no se guarda en `localStorage`.
- **Logout:** revoca la sesión en PostgreSQL, revoca refresh tokens, borra la cookie y redirige al
  `endsession` del proveedor cuando corresponda.
- **Revocación:** suspender/deshabilitar un usuario o quitar un rol/scope invalida sus sesiones en
  el siguiente request o en un máximo acotado; no se espera al refresh.

### 5.3 DataProtection

El key ring ya se configura con `DataProtection:KeyRingPath` en stage. En la implementación OIDC
será obligatorio para cookies, estado/autorización y nonce. Las claves deben persistirse en un
volumen o gestor de secretos, rotarse y no perderse entre réplicas. La API no debe arrancar en
stage/producción con un key ring efímero para autenticación interactiva.

## 6. Superficie HTTP de autenticación

| Endpoint | Método | Auth | Propósito |
|---|---|---|---|
| `/auth/login` | GET | Anónimo | Inicia Authorization Code + PKCE; guarda `state`, `nonce` y `return_url` en la sesión de protección |
| `/auth/callback` | GET | Proveedor | Valida `state`, canjea code, crea sesión; ubica al dashboard |
| `/auth/session` | GET | Sesión | Devuelve `user`, `scopes`, `tenants`, `csrfToken`, `expiresAt` |
| `/auth/logout` | POST | Sesión + CSRF | Revoca sesión y refresh; limpia cookie |
| `/v1/admin/*` | GET/POST/PUT/PATCH | Sesión o puente temporal | La sesión OIDC reemplaza al operator token para navegador |
| `/v1/entitlements/evaluate` | POST | Service/OIDC client credentials | La app no usa cookie de usuario |

El fallback sigue siendo **denegación por defecto**. `/health` y `/version` son las únicas rutas
anónimas; el resto exige un principal válido.

## 7. Reemplazo gradual de los puentes HMAC

### Fase 0 — F0.2 (esta PR)

- `op1.*` sigue siendo la única autenticación administrativa; `v1.*` sigue siendo la única de
  servicio.
- Se agregan `Idempotency-Key` obligatoria en mutaciones `/v1/admin`, validación estricta de
  `X-Correlation-ID`, motivos obligatorios y filtros de auditoría por vigencia.
- **No** se agrega cookie/JWT OIDC a la API. El contrato queda documentado y no se debilita nada.

### Fase 1 — proveedor OIDC y BFF interactivo

- Implementar Identity + OpenIddict, tablas OIDC, usuarios/roles y sesiones.
- Agregar `/auth/*` y cookie de sesión; el dashboard deja de pedir un operator token.
- La API acepta **además** `op1.*` para automatización y break-glass; ambos caminos tienen
  políticas, scopes y auditoría propios. No se elimina el operator token en esta fase.
- El actor OIDC puebla `actor_user_id`; el operator token sigue poblando `actor_subject` y deja
  `actor_user_id` nulo.
- Criterios de salida: login/logout, MFA, CSRF, revocación, rotación de refresh, pruebas de
  autorización y auditoría; el dashboard no guarda tokens.
- Rollback: deshabilitar `/auth/*` y volver al operator token; no borrar datos de sesión.

### Fase 2 — client credentials para aplicaciones

- Emitir client credentials para cada app con scopes por capacidad y contexto de tenant
  verificado.
- Aceptar `v1.*` y OIDC en paralelo por app, con métricas por app y por token. No se crean
  secretos HMAC nuevos.
- Criterios de salida: todas las apps con client credentials probadas, rotación y revocación
  ensayadas, paridad de evaluación y auditoría.
- Rollback: mantener `v1.*` por app hasta completar la verificación; no desactivar el puente
  global sin un plan por app.

### Fase 3 — retiro de HMAC

- Retirar `op1.*` cuando exista paridad de administración por OIDC, una cuenta de servicio de
  automatización y un break-glass documentado y auditado.
- Retirar `v1.*` cuando ninguna app dependa de él y la ventana de convivencia haya terminado.
- Eliminar secretos HMAC y variables de entorno; rotar los secretos del BFF y de clientes.
- Criterios de salida: búsqueda de `Platform:OperatorTokens`, `Platform:ServiceTokens` y tokens
  `op1.`/`v1.` sin hallazgos en runtime; CI y pruebas de integración por OIDC.

## 8. No debilitamiento: invariantes

Cualquier implementación OIDC debe conservar estos invariantes:

1. Tenant y app se resuelven en el servidor; el body no los define.
2. Default deny; no hay endpoints anónimos nuevos fuera de los propios del proveedor OIDC
   (discovery, JWKS, authorize, token, revoke, endsession, userinfo según su contrato),
   login/callback y health.
3. `platform.admin` y `platform.audit.read` son privilegios explícitos y separados.
4. La auditoría de cambios es append-only; el actor OIDC se registra y no reemplaza el motivo ni
   la correlación.
5. La cookie de sesión no se expone a JavaScript; no se guardan tokens OIDC en `localStorage`.
6. MFA obligatorio para roles privilegiados; sesiones revocables y refresh rotado.
7. Todo cambio de autenticación se acompaña de pruebas de acceso no autorizado y de auditoría, y
   se documenta en un ADR o addendum aprobado.
8. Los roles PostgreSQL de lectura/admin/auditoría y sus grants no se amplían por conveniencia de
   la UI.

## 9. Esquema objetivo (identidad/OIDC migrados en 0007; sesiones y account_links pendientes)

La migración `0007_identity_oidc.sql` crea/extiende las tablas de Identity y OpenIddict y los
grants de `platform_admin`; `platform.sessions` y `platform.account_links` siguen sin migrar.

Además de `platform.users` y `platform.memberships` existentes:

```text
platform.sessions
  id uuid pk
  user_id uuid fk platform.users
  client_id text
  created_at timestamptz
  last_seen_at timestamptz
  expires_at timestamptz
  revoked_at timestamptz
  revoked_reason text
  mfa_level text
  ip_hash text
  user_agent_hash text
  unique (id)
```

- OpenIddict/Identity crea sus tablas propias en el esquema `platform` o en un esquema de
  identidad dedicado; deben ser propiedad del migrador y no de `platform_app`/`platform_admin`.
- `platform.account_links` se implementa según ADR-001 §2.
- No se migran hashes de contraseña desde Supabase Auth. Los usuarios existentes reciben
  invitación o restablecimiento; las cuentas locales de las apps permanecen hasta el link.

## 10. Criterios de aceptación del contrato

- [ ] Discovery y JWKS publicados con issuer HTTPS y rotación de claves.
- [ ] Authorization Code + PKCE; sin implicit ni password grant.
- [ ] Cookie `HttpOnly`, `Secure`, `SameSite=Lax`, sin `Domain`; CSRF obligatorio en mutaciones.
- [ ] Access ≤ 10 min, ID ≤ 10 min, refresh rotado y revocable, sesión con idle/absoluto.
- [ ] MFA para `platform.admin` y `platform.audit.read`.
- [ ] Default deny y scopes equivalentes a los puentes actuales.
- [ ] `actor_user_id` poblado en auditoría; `sub` estable; tenant resuelto por servidor.
- [ ] Operator/service tokens conviven por fase, con métricas y rollback.
- [ ] Sin Supabase Auth; PostgreSQL es el único almacén.
- [ ] Pruebas de login, logout, revocación, CSRF, acceso no autorizado y auditoría en CI.
