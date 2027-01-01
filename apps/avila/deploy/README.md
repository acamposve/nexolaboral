# Avila staging deployment

This directory contains the application-only packaging for the shared `nexolaboral-stage` host.
The platform owns PostgreSQL, OIDC and Caddy; Avila has its own Compose project, its own database
and joins the platform's external networks. Avila is API-only: there is no frontend or worker in
this cut.

## Services

| Service | Purpose |
|---|---|
| `avila-api` | ASP.NET Core API, `expose 8080`, no published ports, `Web:PathBase=/avila` |
| `migrator` | One-shot `Avila.Migrator` in profile `tools` |

`avila-api` joins `nexolaboral-stage_platform-internal` (to reach `platform-postgres`) and
`nexolaboral-stage_platform-edge` (to be reached by Caddy as `avila-api:8080`). It has no runtime
volumes: the application is stateless and all persistent data is PostgreSQL.

The image is built by `Dockerfile` with .NET SDK 10 and `aspnet:10.0`, runs as the image's
non-root `APP_UID`, and uses a read-only root filesystem with `/tmp` as tmpfs. There is no Node
stage because there is no frontend. The GitHub Packages token is mounted as the BuildKit secret
`nuget_token` and is never baked into an image layer.

## Migrator

`Avila.Migrator` applies all **43 migrations** across the eight DbContexts in the dependency order
verified by `tests/Avila.ProductionTests/ProductionFixture.cs`:

1. `admin`
2. `inventory`
3. `sales`
4. `billing`
5. `purchasing`
6. `accounting`
7. `platform`
8. `identity`

The platform migrations register RLS policies for module tables, so `platform` must run after the
module schemas. Identity is independent and runs last. The migrator then applies
`deploy/sql/02-grant-app-roles.sql` (the explicit grant section of `ops/postgres/roles.sql`) as the
`avila_migrator` owner. It never runs at API startup and never invokes `Avila.SeedTool` (there is no
seed tool in this app).

## One-time database provisioning

The platform PostgreSQL server already exists. Avila needs a separate database and four roles:

| Role | Use |
|---|---|
| `avila_migrator` | Database owner and DDL role used only by the one-shot migrator |
| `avila_app` | Runtime tenant role, not owner, `NOBYPASSRLS`, explicit business/platform grants |
| `avila_identity` | Identity schema only, not owner, `NOBYPASSRLS` |
| `avila_platform` | Global tenant records and tenant lifecycle only, `NOBYPASSRLS` |

Run the idempotent script from `apps/avila` with the platform maintenance credentials and four role
passwords from the secret store:

```sh
export PGHOST=platform-postgres
export PGPORT=5432
export PGUSER=platform_migrator
export PGPASSWORD='<maintenance-password>'
export AVILA_MIGRATOR_PASSWORD='<migrator-password>'
export AVILA_APP_PASSWORD='<app-password>'
export AVILA_IDENTITY_PASSWORD='<identity-password>'
export AVILA_PLATFORM_PASSWORD='<platform-password>'

sh deploy/provision-database.sh
```

The example assumes a `psql` client with DNS access to `platform-postgres`. From the droplet host,
run it from a one-shot `postgres:18-alpine` container attached to
`nexolaboral-stage_platform-internal` (or from inside the platform database container) with
`deploy/` readable. The script creates the roles and database if absent and, when the Avila schema
already exists, applies the explicit grants. Before the first migration it skips the grants and
prints that the migrator will apply them. The migrator always applies them after its migrations.
Re-running the script is safe and idempotent.

The application never runs migrations at startup.

## Authentication and entitlements

This cut keeps Avila's local identity subsystem and TOTP MFA. It does **not** register a
`platform-oidc` client. The OIDC/MFA/tenant-mapping decision is a separate product decision.

`Platform:Entitlements` remains disabled by default and the deploy workflow writes
`Platform__Entitlements__Enabled=false`. Activating it requires the existing platform capability
provisioning, a service token for Avila, and an explicit change to the deployment environment. The
API validates that configuration at startup when enabled.

## GitHub environment `staging`

### Variables

| Name | Value |
|---|---|
| `AVILA_PUBLIC_BASE_URL` | `https://209-38-70-87.sslip.io/avila` (no trailing slash) |
| `AVILA_KNOWN_PROXIES` | IP of the `platform-edge` Caddy container on the platform-edge network |
| `SSH_HOST` | Droplet public IPv4 |
| `SSH_USER` | Deployment user on the droplet |

### Secrets

| Name | Value |
|---|---|
| `AVILA_APP_DB_CONNECTION` | Keyword connection string for `avila_app`, including `Host=platform-postgres;Port=5432;Database=avila;Username=avila_app;...;SSL Mode=Disable` |
| `AVILA_IDENTITY_DB_CONNECTION` | Keyword connection string for `avila_identity`, same database/server |
| `AVILA_MIGRATOR_DB_CONNECTION` | Keyword connection string for `avila_migrator`, same database/server |
| `AVILA_MFA_SECRET_KEY` | Base64-encoded 32-byte key for `Identity:MfaSecretKey` |
| `SSH_PRIVATE_KEY` | Deploy key |
| `SSH_KNOWN_HOSTS` | Pinned host key |

The three connection strings are the only place the database passwords are passed to the deploy
job. They are written to host-only files (mode `600`) and never echoed. `SSL Mode=Disable` matches
the internal platform Docker network; if PostgreSQL TLS is enabled later, update all three
connection strings.

Optional secrets if those integrations are enabled later: `AVILA_SERVICE_TOKEN` (entitlements) and
SMTP credentials (`Email:Smtp:*`). The current workflow does not require them.

## Deploy order

1. Merge the PR and run `platform-deploy.yml` once so the shared edge installs the `/avila` route.
   Before the Avila stack exists that route can answer 502; it does not affect the existing platform,
   Convenciones or BPlaboral routes.
2. Provision the database and roles with `provision-database.sh` and create the Avila credentials.
3. If using platform entitlements, provision the Avila tenant mapping, capabilities, kill switches
   and service token.
4. Dispatch `avila-deploy.yml` on `main` with `confirm=deploy`.
5. The workflow builds and pushes the image to GHCR, writes `.env` and `.migrator.env`, runs the
   migrator with stdin redirected from `/dev/null`, starts the API and verifies `/avila/`,
   `/avila/health/ready`, the platform and the existing application routes.

The workflow uses the shared `deploy-staging` concurrency group and the `staging` environment. A
failed deployment restores the previous environment/compose files and recreates the previous image
when one exists. `/avila` redirects with 308 to `/avila/`; the canonical public base remains
`/avila/`.
