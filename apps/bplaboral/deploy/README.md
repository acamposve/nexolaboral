# BPlaboral staging deployment

This directory contains the application-only packaging for the shared `nexolaboral-stage` host.
The platform owns PostgreSQL, OIDC and Caddy; BPlaboral has its own Compose project, its own
database and its own volumes, and joins the platform's external networks.

## Services

| Service | Purpose |
|---|---|
| `bplaboral-web` | ASP.NET Core API + SPA, `expose 8080`, no published ports, `Web:PathBase=/bplaboral` |
| `migrator` | One-shot `Bplaboral.Migrator` in profile `tools`; applies the 38 EF migrations |

`bplaboral-web` joins `nexolaboral-stage_platform-internal` (to reach `platform-postgres`) and
`nexolaboral-stage_platform-edge` (to be reached by Caddy as `bplaboral-web:8080`). The service is
deliberately not named `web`; that alias belongs to Convenciones on the shared edge.

The image is built by `Dockerfile`:

* Node 26.15.0 builds the Vite SPA with `VITE_BASE_PATH=/bplaboral/app/` and
  `VITE_API_BASE_URL=/bplaboral`.
* .NET SDK 11.0 publishes `Bplaboral.Web` and `Bplaboral.Migrator`; the SPA is copied to
  `wwwroot/app` by the existing MSBuild target.
* The runtime is `aspnet:10.0`, runs as the image's non-root `APP_UID`, and uses a read-only root
  filesystem with `/tmp` as tmpfs.
* The GitHub Packages token is mounted as the BuildKit secret `nuget_token` and is never baked into
  an image layer.

## One-time database provisioning

The platform PostgreSQL server already exists. BPlaboral needs a separate database and two roles:

| Role | Use |
|---|---|
| `bplaboral_migrator` | Database owner and DDL role used only by the one-shot migrator |
| `bplaboral_app` | Runtime role, not owner, `NOBYPASSRLS`, DML/sequence/function grants only |

Run the idempotent script from `apps/bplaboral` with the platform maintenance credentials and the
two role passwords from the secret store:

```sh
export PGHOST=platform-postgres
export PGPORT=5432
export PGUSER=platform_migrator
export PGPASSWORD='<maintenance-password>'
export BPLABORAL_MIGRATOR_PASSWORD='<migrator-password>'
export BPLABORAL_APP_PASSWORD='<app-password>'

sh deploy/provision-database.sh
```

The example assumes a `psql` client with DNS access to `platform-postgres`. From the droplet host,
run it from a one-shot `postgres:18-alpine` container attached to
`nexolaboral-stage_platform-internal` (or from inside the platform database container) with
`deploy/` readable. The script reads the passwords with `\getenv`, so they are not present in the
SQL files or the psql argument list. It creates the roles and database if absent, updates the role
attributes, revokes PUBLIC connect on `bplaboral`, and sets default privileges for objects the
migrator creates later. Re-running it after a migration is safe and is the way to grant the
runtime role access to future tables.

The application never runs migrations at startup and never invokes `Bplaboral.SeedTool`.

## Platform OIDC client registration

The platform OIDC provider does not yet expose an admin API or CLI for clients. Register the public
SPA client once in the platform environment using the same `IOpenIddictApplicationManager`
descriptor used by the platform integration tests (do not hand-insert `identity_applications` SQL;
OpenIddict serializes permissions, requirements and URIs itself):

```csharp
new OpenIddictApplicationDescriptor
{
    ClientId = "bplaboral-web",
    ClientType = ClientTypes.Public,
    ApplicationType = ApplicationTypes.Web,
    ConsentType = ConsentTypes.Systematic,
    DisplayName = "BPlaboral SPA",
    RedirectUris = { new Uri("https://209-38-70-87.sslip.io/bplaboral/app/auth/callback") },
    PostLogoutRedirectUris = { new Uri("https://209-38-70-87.sslip.io/bplaboral/app/sesion") },
    Requirements = { Requirements.Features.ProofKeyForCodeExchange },
    Permissions =
    {
        Permissions.Endpoints.Authorization,
        Permissions.Endpoints.Token,
        Permissions.Endpoints.EndSession,
        Permissions.GrantTypes.AuthorizationCode,
        Permissions.GrantTypes.RefreshToken,
        Permissions.ResponseTypes.Code,
        Permissions.Scopes.Email,
        Permissions.Scopes.Profile,
        Permissions.Scopes.Roles,
        Permissions.Prefixes.Scope + Scopes.OfflineAccess,
    },
}
```

This is a public client: there is no client secret. Do not grant `platform.admin` or
`platform.audit.read` to it. The exact redirect URI and post-logout URI above must match the public
mount `/bplaboral/app/`; a mismatch is rejected by the provider before the code exchange.

## GitHub environment `staging`

### Variables

| Name | Value |
|---|---|
| `BPLABORAL_PUBLIC_BASE_URL` | `https://209-38-70-87.sslip.io/bplaboral` (no trailing slash) |
| `BPLABORAL_OIDC_AUTHORITY` | `https://209-38-70-87.sslip.io` |
| `BPLABORAL_OIDC_CLIENT_ID` | `bplaboral-web` |
| `BPLABORAL_OIDC_REDIRECT_URI` | `https://209-38-70-87.sslip.io/bplaboral/app/auth/callback` |
| `BPLABORAL_KNOWN_PROXIES` | IP of the `platform-edge` Caddy container on the platform-edge network |
| `SSH_HOST` | Droplet public IPv4 |
| `SSH_USER` | Deployment user on the droplet |

`BPLABORAL_KNOWN_PROXIES` is the only address trusted for `X-Forwarded-Proto` besides loopback. It
must match the current `platform-edge` container IP; the platform deployment documents the same
address as `PLATFORM_KNOWN_PROXIES`.

### Secrets

| Name | Value |
|---|---|
| `BPLABORAL_APP_DB_CONNECTION` | Keyword connection string for `bplaboral_app`, including `Host=platform-postgres;Port=5432;Database=bplaboral;Username=bplaboral_app;...;SSL Mode=Disable` |
| `BPLABORAL_MIGRATOR_DB_CONNECTION` | Keyword connection string for `bplaboral_migrator`, same database/server |
| `SSH_PRIVATE_KEY` | Deploy key |
| `SSH_KNOWN_HOSTS` | Pinned host key |

The connection strings are the only place the database passwords are passed to the deploy job.
They are written to host-only files (mode `600`) and never echoed. `SSL Mode=Disable` matches the
internal platform Docker network; if PostgreSQL TLS is enabled later, update both connection
strings.

## Deploy order

1. Merge the PR and run `platform-deploy.yml` once so the shared edge installs the
   `/bplaboral/*` route. Before the BPlaboral stack exists that route can answer 502; it does not
   affect the existing platform or Convenciones routes.
2. Provision the database and roles with `provision-database.sh` and register the OIDC client.
3. Dispatch `bplaboral-deploy.yml` on `main` with `confirm=deploy`.
4. The workflow builds and pushes the image to GHCR, writes `.env` and `.migrator.env`, runs the
   migrator with stdin redirected from `/dev/null`, starts the web service and verifies the public
   redirect, SPA, readiness and existing platform/Convenciones health.

The workflow uses the shared `deploy-staging` concurrency group and the `staging` environment. A
failed deployment restores the previous environment/compose files and recreates the previous image
when one exists. `/bplaboral` and `/bplaboral/` redirect with 308 to `/bplaboral/app/`; the
canonical public SPA base remains `/bplaboral/app/`.
