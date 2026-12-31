# Deployment — staging on the shared platform edge and PostgreSQL

**Status:** deployed on the shared `nexolaboral-stage` droplet at
`https://209-38-70-87.sslip.io/convenciones/`. The platform (`platform/`) is deployed by
`.github/workflows/platform-deploy.yml`; Convenciones is deployed by
`.github/workflows/convenciones-deploy.yml`. Both deployments are manual and gated.
**Environment:** exactly one, `staging`. Continuous integration is separate and never deploys.
**Public address:** `${CONVENCIONES_PUBLIC_BASE_URL}` — the shared platform edge terminates TLS and
reaches `web:80` over `nexolaboral-stage_platform-edge`; no Convenciones Caddy is started.
**AI worker:** `Worker__Enabled=false` by default. A scoped window is enabled only through the
`worker-enable` stage, with an allowlist, a UTC deadline and an independent watchdog; see the
[staging AI runbook](staging-ai-runbook.md). Since F1 the worker also requires the NexoLaboral
platform entitlement gate (`Platform:Entitlements`); it evaluates `convenciones.worker.process`
before claiming and fails closed when the platform or kill switch denies. See
[platform-entitlements.md](platform-entitlements.md).

---

## 1. What runs where

```
                    Internet
              :80 and :443 (platform-edge)
                ┌──────▼───────┐
                │ platform-edge│  TLS termination, HTTP → HTTPS redirect
                └──────┬───────┘
                       │ nexolaboral-stage_platform-edge
                ┌──────▼───────┐
                │   web (nginx)│  serves the SPA, proxies /api/ and /health/
                └──────┬───────┘
                       │ internal docker network
                ┌──────▼───────┐
                │  api (.NET)  │  :8080, never published
                └──────┬───────┘
                       │ nexolaboral-stage_platform-internal
                ┌──────▼───────────────────────┐
                │ platform PostgreSQL + OIDC   │
                │ provider (platform-edge)     │
                └──────────────────────────────┘
                       │ convenciones_documents_data volume
                ┌──────▼───────────────────────┐
                │ api + worker local storage   │
                └──────────────────────────────┘
```

| Piece | Implementation |
|---|---|
| Host | One DigitalOcean Droplet, Ubuntu 24.04, Docker Engine + Compose plugin |
| TLS termination | Shared platform edge in front of nginx; no Convenciones Caddy |
| Reverse proxy | nginx, inside the `web` image (`deploy/nginx.conf`) |
| API | `Dockerfile` image (API + migrator), non-root (`uid 1654`), read-only root filesystem |
| Database | `platform-postgres` (the platform PostgreSQL 18 container), database `convenciones`, reached over the platform network |
| Auth | Platform OIDC (`platform-oidc`, the provider served by `platform-api` with ASP.NET Core Identity + OpenIddict); the API validates JWTs through the platform discovery document/JWKS, and the SPA uses Authorization Code + PKCE |
| Storage | Local private volume `convenciones_documents_data`, mounted in both API and worker |
| Images | GHCR, tagged with the commit SHA, pulled by the droplet |
| Migrations | `Convenciones.Migrator` inside the API image, run as a one-shot service before `up` |
| Platform boundary | `platform-postgres` and the platform OIDC provider are owned by the platform deployment (`platform-deploy.yml`) |

The API is addressed through `/api` inside the web container; `Api__PathBase=/api` makes the API strip
the prefix, so no route changed and the SPA keeps `/documents`, `/agreements`, … as its own client-side
routes. Publicly, the SPA is served under `/convenciones/` and calls `/convenciones/api/...`; the edge
strips `/convenciones` before reaching the web container.

### 1.1 Platform-edge connection

Convenciones no longer publishes ports 80/443. It joins the external
`nexolaboral-stage_platform-edge` network, and the shared platform edge routes `/convenciones/*` to
`web:80` (`deploy/nginx.conf` then serves the SPA and proxies `/api/` to the API). The platform
prefixes (`/v1/*`, `/connect/*`, `/oauth2/*`, `/.well-known/*`, `/health`, `/health/*`, `/version` and
`/dashboard/*`) remain on the platform services. The deploy workflow requires
`CONVENCIONES_PUBLIC_BASE_URL` and `CONVENCIONES_OIDC_REDIRECT_URI`; the latter must be the exact
redirect URI registered in the platform OIDC client.

The SPA is built with `VITE_BASE_PATH=/convenciones/` and `VITE_API_BASE_URL=/convenciones/api`; its
router basename is `/convenciones`. The build-time settings are supplied by the deploy workflow, not
by `.env`.

### 1.2 Two deployment workflows on one host

- **Platform:** `.github/workflows/platform-deploy.yml` is dispatched manually with `confirm=deploy` on
  `main`. It syncs `platform/` to `/opt/nexolaboral`, applies the platform migrations to
  `platform-postgres`, rebuilds `platform-api`, `platform-dashboard` and `platform-edge`, and verifies
  the public discovery, JWKS, health and version endpoints. The platform source owns the OIDC provider
  (`platform-oidc`) and the shared `platform-postgres` container.
- **Convenciones:** `.github/workflows/convenciones-deploy.yml` is dispatched manually with
  `confirm=deploy` on `main`. It builds the API/web images, runs `Convenciones.Migrator` against
  `platform-postgres`, updates `/opt/convenciones`, and verifies `/api/health/ready`.
- Both workflows share the `deploy-staging` concurrency lock and the `staging` environment. A platform
  contract change (for example a new `/v1/admin/users` field) must be deployed first; then the
  Convenciones deployment can consume it.

## 2. Configuration

Everything is injected at deploy time; nothing is baked into an image and nothing is committed.

### GitHub Environment `staging` — secrets

| Name | Purpose | Where it comes from | Consumer |
|---|---|---|---|
| `CONVENCIONES_DB_PASSWORD` | Database authentication | PostgreSQL role password, stored in the secret manager | API, worker and migrator (`Database__Password`/`PasswordBase64`) |
| `SSH_PRIVATE_KEY` | Deploy key | Generated for this deployment, stored outside the repository | Deploy workflow |
| `SSH_KNOWN_HOSTS` | Host-key pinning for SSH | `ssh-keyscan -H <ip>` after the droplet exists | Deploy workflow |
| `PLATFORM_ENTITLEMENTS_SERVICE_TOKEN` | F1 bridge service token `v1.*` for the pilot (`app=convenciones`, tenant) | NexoLaboral platform owner / secret manager; never commit it | Worker (`Platform__Entitlements__ServiceToken`). Optional; the worker gate fails closed without it |
| `PLATFORM_IDENTITY_ADMIN_OPERATOR_SECRET` | Platform operator signing secret (`op1.*`) for server-to-server user provisioning. This is a high-privilege credential. | NexoLaboral platform owner / secret manager; never commit it | API (`Platform__IdentityAdmin__OperatorSecret`). Optional; invitations fail closed with `identity_not_configured` without it |
| `STAGING_OIDC_USER_A_PASSWORD`, `STAGING_OIDC_USER_B_PASSWORD` | Credentials of the pre-provisioned platform users used by the staging exercise | Platform owner; never commit them | Staging exercise scripts only |
| `STAGING_OIDC_SMOKE_PASSWORD` | Credential of the pre-provisioned smoke user | Platform owner; never commit it | Release smoke gate only |

### GitHub Environment `staging` — variables

| Name | Value |
|---|---|
| `CONVENCIONES_PUBLIC_BASE_URL` | Public base where the platform edge routes to `web:80`, for example `https://209-38-70-87.sslip.io/convenciones` (no trailing slash) |
| `CONVENCIONES_OIDC_CLIENT_ID` | Public SPA client id registered in the platform OIDC provider |
| `CONVENCIONES_OIDC_REDIRECT_URI` | Exact registered redirect URI, `{public-base}/auth/callback` |
| `CONVENCIONES_DB_HOST` | `platform-postgres` |
| `CONVENCIONES_DB_PORT` | `5432` |
| `CONVENCIONES_DB_NAME` | `convenciones` |
| `CONVENCIONES_DB_USER` | `convenciones_app` |
| `CONVENCIONES_DB_SSLMODE` | `disable` on the internal platform network; `require` over an untrusted network |
| `CONVENCIONES_DB_CONTAINER` | Optional container name used by the staging scripts to run `psql` through SSH; omit for a directly reachable database |
| `STAGING_OIDC_USER_A_EMAIL`, `STAGING_OIDC_USER_A_SUB`, `STAGING_OIDC_USER_B_EMAIL`, `STAGING_OIDC_USER_B_SUB` | Pre-provisioned platform users used by the staging exercise |
| `STAGING_OIDC_SMOKE_EMAIL`, `STAGING_OIDC_SMOKE_SUB` | Pre-provisioned platform user used by the release smoke gate |
| `SSH_HOST` | Droplet public IPv4 |
| `SSH_USER` | Deployment user on the droplet |
| `PLATFORM_ENTITLEMENTS_BASE_URL` | NexoLaboral platform API base URL for the F1 worker gate (optional until the pilot is configured) |
| `PLATFORM_ENTITLEMENTS_WORKER_CAPABILITY` | Capability key; defaults to `convenciones.worker.process` |
| `PLATFORM_ENTITLEMENTS_SERVICE_TOKEN_FILE` | Optional mounted secret-file path, read on every evaluation for token rotation; alternative to the token secret |

The database password is passed as a separate value and assembled into the Npgsql connection string
inside the process (`NpgsqlConnectionStringBuilder`), so an env-file quoting mistake cannot corrupt it
or leak it into a log.

The deploy workflow sets `Jwt__Issuer` to `https://209-38-70-87.sslip.io/` (with the trailing slash
reported by the platform discovery document), `Jwt__Audience=platform-api` and
`Jwt__MetadataAddress=https://209-38-70-87.sslip.io/.well-known/openid-configuration`. Issuer matching
is exact; do not drop the slash.

## 3. Deployment flow (`.github/workflows/convenciones-deploy.yml`)

The platform deployment (`platform-deploy.yml`) is separate and must run first when the platform
database, OIDC provider, edge or admin API contract changes. It uses the same manual dispatch and
rollback model in the platform repository documentation. The steps below are the Convenciones side.

1. Dispatched manually (`workflow_dispatch` with `confirm=deploy`) after the PR is merged and its CI is
   green. A merge to `main` never deploys by itself.
2. Builds and pushes the API image and the web image to GHCR, tagged with the commit SHA.
3. Writes `.env` from the environment's secrets and variables, including the optional
   `Platform__Entitlements__*` keys for F1 and `Platform__IdentityAdmin__*` for invitations when
   configured.
4. Copies `.env` (mode 600) and `docker-compose.yml` to `/opt/convenciones` on the droplet, keeping the
   previous `.env` for rollback.
5. Logs the droplet into GHCR with the job's short-lived token.
6. Runs the migrator (`docker compose run --rm --no-deps migrator`) against `platform-postgres`, then
   `docker compose up -d`.
7. Waits for `${CONVENCIONES_PUBLIC_BASE_URL}/api/health/ready` over the public HTTPS address.
8. On any failure, restores the previous `.env` and brings the previous images back up.

### 3.1 Migrations are tracked now

The migrator records every file it applies in `public.schema_migration` and skips what is already
there. This was added after the first deployment proved the original assumption wrong: the runner
replayed every file, so a second deploy would have failed on `create table` for a schema that already
existed.

The already-deployed database was seeded once with the 19 files it had applied, so the next deploy
applies only what is new. A database created from scratch needs no seeding: the table is created on the
first run.

### 3.2 Role membership

PostgreSQL 16 grants the *creator* of a role `ADMIN` but not `SET`, and the API's per-request
`set role app_api` / `set role anon` requires `SET`. Migration `20260108000000_api_role_membership.sql`
grants it explicitly for `app_api`, `anon` and `authenticated`; without it the first deployment
answered `42501 permission denied to set role "app_api"`.

## 4. First run on a fresh environment

1. **Document volume.** Compose creates `convenciones_documents_data` and mounts it at
   `/var/lib/convenciones/documents` in the API and worker. There is no bucket to create.
2. **Platform user.** Provision the person in the platform OIDC provider with the platform admin API
   (`POST /v1/admin/users`, operator token with `platform.admin`) or through the invitation endpoint below,
   and capture the assigned `sub` and email. A new identity receives a temporary initial password that is
   returned once to the administrator.
3. **Local account.** Create the Convenciones account with that `sub` as its id, either through the
   one-time `POST /auth/bootstrap` for the first SuperAdmin, an existing administrator
   (`/admin/users`), or the invitation endpoint. The account, profile and role live in `platform.*`;
   no password is stored in Convenciones.
4. **Sign in** at `${CONVENCIONES_PUBLIC_BASE_URL}/login`. The SPA redirects to the platform provider and
   returns to `${CONVENCIONES_PUBLIC_BASE_URL}/auth/callback`; `${CONVENCIONES_PUBLIC_BASE_URL}/api/me`
   then resolves the local profile and capabilities.
5. **Further users** need both a platform user and a local Convenciones account. Sign-ups stay disabled;
   `POST /users/invitations` provisions both when the platform identity admin service is configured.

### 4.1 Onboarding a platform OIDC user

Convenciones stores no password and the invitation request accepts none. The platform OIDC provider owns
the credential; the local rows only mirror the subject and local roles.

1. **Create the platform user** through the platform's provisioning path (`POST /v1/admin/users`) or let
   the Convenciones invitation endpoint create it. A new identity receives a temporary initial password,
   shown once in the invitation response and never stored locally.
2. **Provision the local account**, either as part of `/users/invitations` (the SPA's `/admin/users` invite
   dialog) or separately with `POST ${CONVENCIONES_PUBLIC_BASE_URL}/api/users` and an existing subject:
   `{ subject: <sub>, email, displayName, phone, companyId, roleKeys: ["administrator"], isBlocked: false, expiresOn: null }`.
   That writes `platform.user_account`, `platform.user_profile`, `platform.user_role` and the audit row.
3. **Order matters.** A person who signs in before the local row exists gets `no_profile`. Provision the
   account first, then ask them to sign in.
4. **Verify** with them: `${CONVENCIONES_PUBLIC_BASE_URL}/api/me` returns the profile and capabilities,
   the first screen loads, and — for a company administrator — no other company's data is visible.

`/users/invitations` requires `Platform__IdentityAdmin__BaseUrl` and
`Platform__IdentityAdmin__OperatorSecret` in the API environment; without them it fails closed with
`503 identity_not_configured`. The SPA's invite dialog displays the one-time temporary password after a
successful creation. The platform login page owns password changes and recovery.

## 5. Verification (what "deployed" means)

| Check | How |
|---|---|
| API process is up | `docker compose ps`, `/health/live` |
| Database reachable and schema applied | `/health/ready` returns 200; it checks `app` schema presence |
| Operational report reachable for the probe, and only there | On the droplet, `curl -fsS http://127.0.0.1:8081/health/ops` returns 200 JSON; `curl -s -o /dev/null -w '%{http_code}' ${CONVENCIONES_PUBLIC_BASE_URL}/health/ops` returns 404; `ss -ltn` shows `127.0.0.1:8081` and nothing else |
| Migrations applied | The deploy job fails if the migrator exits non-zero |
| Web served | `curl -I ${CONVENCIONES_PUBLIC_BASE_URL}/` returns 200 with `text/html` |
| TLS | The shared platform edge holds the certificate and redirects HTTP to HTTPS |
| Auth works | Sign in through the SPA; `GET ${CONVENCIONES_PUBLIC_BASE_URL}/api/me` returns the profile |
| Uploads work | Upload a PDF; the API and worker share the `convenciones_documents_data` volume |
| Tenant isolation | Company A user cannot read company B documents or agreements |
| No secrets in the bundle | `pnpm build` fails on a server-only credential marker; verified again in CI |
| No secrets in logs | The workflow never echoes secret values; `docker compose config` is not printed |
| Container restart | `sudo reboot`; `docker compose ps` shows both services up (restart policy) |
| Firewall | 22 is the deployment path; Convenciones publishes no 80/443 (the platform edge owns them) and no 5432. The API's loopback probe remains `127.0.0.1:8081` |

## 6. Rollback

Automatic: a failed deploy restores the previous `.env` and starts the previous images.

On the first deployment after the platform-edge cutover, the previous compose file still contains a
`caddy` service. The rollback deliberately does **not** restore that compose file: it restores the
previous `.env` and images under the current, Caddy-free compose, because starting the old Caddy
would conflict with the platform edge on 80/443. The platform-edge route must remain in place for
that rollback to be reachable.

Manual:

```bash
ssh <user>@<ip>
cd /opt/convenciones
cp .env.previous .env        # the previous commit's images
docker compose up -d --remove-orphans
curl -fsS "${CONVENCIONES_PUBLIC_BASE_URL}/api/health/ready"
```

The previous images stay on the droplet until `docker image prune`. Migrations are forward-only; a
rollback restores the binary, not the schema, so a schema-changing release needs its own reverse
migration (none in this MVP).

## 7. Known limitations

1. **Shared platform edge.** The Convenciones hostname/path and its certificate are owned by the
   platform edge, not by this stack. Route `web:80` on `nexolaboral-stage_platform-edge`; changing the
   public hostname is a platform-edge decision, not a code change.
2. **Platform database lifecycle.** Backups, upgrades and pausing of `platform-postgres` are owned by
   the platform deployment; Convenciones owns no identity or storage provider. The Convenciones
   unified backup workflow covers its own database and `convenciones_documents_data` volume.
3. **Single droplet.** No redundancy; a reboot takes the service down for seconds. Document bytes live
   on the `convenciones_documents_data` volume. The unified `.github/workflows/convenciones-backup.yml`
   includes the database and the volume via `BACKUP_STORAGE_ROOT`; its runner must have the volume
   mounted there or the job fails closed. Its schedule remains disabled until `BACKUP_ENABLED=true`.
4. **Tenant isolation is enforced by RLS** through `SET ROLE app_api`, not by a separate database user
   per tenant. The connection user is `convenciones_app` (member of `app_api` and `anon`), and every request
   switches role; a code path that opened a connection without the interceptor would bypass RLS.
5. **A loopback port exists for the operator probe.** The `api` service publishes `127.0.0.1:8081:8080` so
   the scheduled probe can read `/health/ops`; the public edge answers `404` for that path
   ([monitoring.md](monitoring.md)). Anything running on the droplet can read it, and a compose edit that
   drops the `127.0.0.1:` prefix would publish diagnostics — the probe fails P1 if the bind changes.
6. **First-run company setup.** There is no company-creation screen yet. A new environment needs the
   documented one-time `app.company` row plus the SuperAdmin `platform.user_profile.company_id`; staging
   already has the pilot company and its local SuperAdmin account.

## 8. Monthly cost

| Item | Cost |
|---|---|
| DigitalOcean Droplet 1 vCPU / 2 GB | **$12** |
| GitHub Actions (private repo, 2,000 min/month) | **$0** |
| Domain | none (`sslip.io` subdomain; certificate via Let's Encrypt) |
| **Total** | **$12/month** plus the shared platform stack |
