# Platform OIDC, public path base and staging runtime

This document records the application-side contract for running BPlaboral behind the shared
`nexolaboral-stage` edge. The container, Caddy route and deployment workflow live in
[`deploy/README.md`](../deploy/README.md).

## Public path base

| Setting | Value |
|---|---|
| ASP.NET Core | `Web:PathBase=/bplaboral` |
| Vite (build) | `VITE_BASE_PATH=/bplaboral/app/` |
| API (build) | `VITE_API_BASE_URL=/bplaboral` |
| Canonical SPA base | `https://<host>/bplaboral/app/` |

`Web:PathBase` is empty by default so local development and the existing root-mounted tests keep
working. When it is set, the host calls `UsePathBase` before static files, legacy/React redirects
and routing. Those redirects are prefixed with the request path base. The cookie and antiforgery
cookies keep `Path=/` because deployed cookies use the `__Host-` prefix.

The SPA is still mounted at `/app` inside the application. The shared edge must therefore route
`/bplaboral/*` without stripping the prefix (or use an equivalent path-base configuration) and
redirect `/bplaboral/` to `/bplaboral/app/`. The generated API paths already include `/api/v1`,
so `VITE_API_BASE_URL` must be `/bplaboral`, not `/bplaboral/api`.

## Platform OIDC

The platform provider is served by `platform-api` (`platform-oidc`). The API validates Bearer
access tokens against the configured discovery/JWKS and maps the stable `sub` claim to a local
`AppUser`:

| Setting | Purpose |
|---|---|
| `Platform:Oidc:Enabled` | Default `false`; keeps the local cookie login only |
| `Platform:Oidc:Authority` | Public platform origin, for example `https://209-38-70-87.sslip.io` |
| `Platform:Oidc:Issuer` | Exact issuer; defaults to `Authority` plus `/` |
| `Platform:Oidc:Audience` | Default `platform-api` |
| `Platform:Oidc:MetadataAddress` | Default `Authority/.well-known/openid-configuration` |
| `Platform:Oidc:RequireHttpsMetadata` | Default `true` |
| `Platform:Oidc:LinkByEmail` | Default `true`; links an existing local account by verified e-mail |

The SPA uses Authorization Code + PKCE and a `nonce`. Public build settings are
`VITE_OIDC_AUTHORITY`, `VITE_OIDC_CLIENT_ID` and `VITE_OIDC_REDIRECT_URI`. They must all be
present or all absent; a partial configuration is rejected. The expected callback for the stage
mount is `https://<host>/bplaboral/app/auth/callback`.

After the SPA exchanges the code, it sends the access token once to
`POST /api/v1/auth/oidc/session`. The API validates the JWT, resolves the local account and issues
the same HttpOnly cookie session and CSRF contract used by the existing SPA. The access token is
not persisted in browser storage. Local password login remains available as a fallback while the
migration is in progress.

The local account remains the authority for tenant, role and account status. The first OIDC
sign-in can link a local account only when the provider reports `email_verified=true` and exactly
one local account matches the normalized e-mail. The link is stored in `app_users.PlatformSubject`
with a filtered unique index (`AddPlatformSubject` migration); RLS policy and role boundaries do
not change.

## Staging runtime decisions

- `Storage:Documents:Root` is the single document root key for both startup validation and the
  file store. `Storage:DocumentsRoot` is not accepted.
- Staging does not have an OpenTelemetry collector or an external audit sink yet. `Telemetry:OtlpEndpoint`
  and `Audit:Sink` are optional in Staging unless `Telemetry:Required` / `Audit:Required` is set.
  When an endpoint is configured it must be an absolute http(s) URL; an invalid value fails
  startup. Production keeps the previous fail-closed defaults.
- `Web:KnownProxies` and `Web:KnownNetworks` add the platform edge to the loopback trust list.
  Invalid addresses or CIDRs fail startup. `X-Forwarded-Host` is never trusted.
