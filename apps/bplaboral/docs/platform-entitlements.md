# NexoLaboral platform entitlements and tenant RLS (F1)

**Status:** implementation baseline for the F1 admission of BP Laboral. The RLS migration and the
optional entitlements gate are in place; the platform-side app/tenant/mapping/token provisioning
and the bounded stage verification remain external to this repository.

**Contract:** `acamposve/nexolaboral-platform` SDK `1.0.0` (tag `sdk-v1.0.0`; contract base
`c0cd888`), `docs/SDK_INTEGRATION_CONTRACT.md`, `docs/adr/ADR-002-tenancy-and-rls.md` §3 and
`docs/F1_STAGE_ADMISSION_CHECKLIST.md` §2. PostgreSQL is the only database; the platform control
plane is reached only through the HTTPS entitlements API. There is no shared table, no cross-app
foreign key and no direct platform-database connection.

## 1. RLS inventory (53 application tables)

The migration `20261229011823_AddTenantRowLevelSecurity` enables and forces RLS on every
application table and creates one `tenant_isolation` policy per table. There is no
`USING (true)` policy.

| Group | Tables | Policy |
|---|---|---|
| Direct `TenantId`, tenant-scoped (36) | `benefits`, `benefit_level_assignments`, `benefit_level_audits`, `benefits_import_staging_rows`, `organizational_levels`, `companies`, `glossary_entries`, `interest_links`, `stored_documents`, `departments`, `job_descriptions`, `job_description_items`, `job_roles`, `user_department_access`, `imported_valuations`, `legacy_import_staging_rows`, `legacy_import_targets`, `slice2_import_staging_rows`, `export_audits`, `user_management_audits`, `compensation_period_inputs`, `legacy_month_codes`, `payroll_entries`, `payroll_import_staging_rows`, `periods`, `period_audits`, `performance_competencies`, `performance_evaluations`, `performance_import_staging_rows`, `performance_objectives`, `performance_evaluation_revisions`, `performance_tasks`, `performance_task_revisions`, `job_valuations`, `salary_band_audits`, `salary_band_parameters` | `bplaboral_tenant_allows("TenantId")` in `USING` and `WITH CHECK` |
| Identity registry (2) | `tenants`, `app_users` | own tenant or platform admin, plus the narrow `app.identity_lookup` exception used only by the identity services |
| Shared catalog (1) | `catalog_items` | platform admin, or authenticated active shared rows, or the customer's own active rows; writes are platform admin or the customer's own non-shared rows |
| Company-derived (6) | `company_matrices`, `company_product_services`, `company_profile_audits`, `company_sectors`, `company_salary_scales`, `company_salary_scale_bands` | ownership proven through `companies` / `company_salary_scales`; no row is visible without a company of the current tenant |
| Platform-operational/global without a canonical tenant column (8) | `benefits_import_quarantine_records`, `benefits_legacy_archive`, `legacy_import_batches`, `legacy_quarantine_records`, `slice2_import_quarantine`, `payroll_import_quarantine_records`, `performance_import_quarantine_records`, `valuation_score_snapshots` | platform admin only |

`tenants` and `app_users` are covered separately because authentication must look up a user by
e-mail and resolve the tenant before a tenant context exists. The `app.identity_lookup` session
flag is set on the server by `AuthenticationService`, `RegistrationService`, the e-mail-change path
and the user-administration create/update paths; it is never accepted from a request field. Its RLS
effect is limited to `app_users` and `tenants`, not to the other 51 tables.

### 1.1 Session settings

`BplaboralDbContext` installs a connection interceptor that applies these PostgreSQL settings on
every connection open, from the server-resolved `ITenantContext`:

```text
app.tenant_id        bigint as text (empty for anonymous)
app.is_platform_admin true/false
app.is_authenticated  true/false
app.tenant_kind       Customer / ReferenceTest / empty
app.identity_lookup   true/false
```

The EF query filters remain in place as the first application-level barrier; RLS is the database
backstop. The application role must be **not** a superuser, **not** the table owner and have
**NOBYPASSRLS**; the integration tests create exactly such a role and assert all three properties.

Role provisioning remains an operator action (not a secret-bearing migration): create
`bplaboral_app` with `NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOBYPASSRLS`, grant `USAGE` on
schema `public`, DML on the application tables, `USAGE, SELECT` on sequences and `EXECUTE` on the
schema functions. The password comes from the staging secret store and is never committed here.
`FORCE ROW LEVEL SECURITY` means even the table owner is subject to the policies; a non-superuser
migrator that needs to read or write tenant rows must set the same session settings for that
operation.

### 1.2 Identity lookup exception (accepted)

Login, registration and global e-mail uniqueness must find a user before the tenant is known. The
identity services set `app.identity_lookup = true` on the scoped connection; the `app_users` and
`tenants` policies honor it and no other table does. A customer request that never calls those
services keeps the flag false. This is an explicit, narrow exception needed by the existing login
contract, not a general tenant bypass.

## 2. SDK integration

The reference .NET client is consumed as the official **`NexoLaboral.Entitlements.Client` 1.0.0**
package (exact version, no floating ranges) published to GitHub Packages from
`acamposve/nexolaboral-platform` tag `sdk-v1.0.0`. It replaced the previously vendored copy
(`EntitlementsClient.cs` @ `c0cd888`, deleted) via `PackageReference` in
[`src/Bplaboral.Application/Bplaboral.Application.csproj`](../src/Bplaboral.Application/Bplaboral.Application.csproj)
(version pinned in `Directory.Packages.props`). The package namespace is
`NexoLaboral.Entitlements.Client`; the public API and contract behavior are unchanged.

- Feed: `nuget.config` maps only `NexoLaboral.*` to
  `https://nuget.pkg.github.com/acamposve/index.json`; everything else keeps resolving from
  nuget.org. No credentials live in the file. CI authenticates with `GITHUB_TOKEN`
  (`packages: read`) via `setup-dotnet` `source-url`; local builds need a token with
  `read:packages` out of band (user-level `nuget.config`) or `dotnet restore` fails with 401
  against `nuget.pkg.github.com`.
- Stage deploy (P7 readiness): bp-laboral ships **without Docker** — the droplet deployment
  (`do-droplet-test-deploy.yml`) restores, builds and publishes on the GitHub Actions runner and
  rsyncs the bundle to the droplet (systemd service `bplaboral-web`). There is no image build,
  so no BuildKit secret is needed; the deploy job authenticates the locked restore with
  `GITHUB_TOKEN` (`packages: read`) via `setup-dotnet` `source-url`. A local rehearsal of the
  same steps needs a `read:packages` token out of band (user-level `nuget.config`).

- Cache key: `(app, tenant, capability)` read from the current service token payload; the client
  defaults to a 30 s TTL clamped at 60 s.
- Fail-closed: network error, timeout, 5xx, 401/403/429 or malformed body returns `allowed=false`,
  `source="fail_closed"` and is not cached.
- Kill switch: `source="kill_switch"` or `reason="kill_switch_active"` is never cached; the gate
  also defensively forces `allowed=false` for either marker.
- Correlation: each request carries `X-Correlation-ID`; callers may pass the request correlation id
  (for example `CorrelationContext.Current`); otherwise the gate generates `bplaboral-<uuid>`.
- The token is resolved on every evaluation; no token or Authorization value is logged.

## 3. Tenant mapping and gate

The server-resolved `ITenantContextAccessor` is the only source of identity. `PlatformEntitlementGate`
accepts no tenant id and never reads one from the body, query or header. It resolves the current
customer tenant and looks up that local tenant's service token:

```text
current customer tenant id -> Platform:Entitlements:TenantServiceTokens:<id>
                               or TenantServiceTokenFiles:<id> (file read per call)
```

The platform side must map the same local numeric tenant id as
`platform.tenant_apps.external_tenant_ref` (bigint stored as text). The token's own `tid` is the
platform tenant UUID; the application never accepts it from a request and does not need to store it.
A missing/mismatched mapping, a non-customer context, a non-`bplaboral.*` capability or a disabled
integration all return `allowed=false`, `source="fail_closed"`.

### Configuration (optional, disabled by default)

```text
Platform__Entitlements__Enabled=false
Platform__Entitlements__BaseUrl=https://<platform-host>
Platform__Entitlements__AppKey=bplaboral
Platform__Entitlements__TenantServiceTokens__9001=<v1 service token for tenant 9001>
Platform__Entitlements__TenantServiceTokenFiles__9001=/run/secrets/bplaboral-tenant-9001-token
Platform__Entitlements__CacheTtlSeconds=30
Platform__Entitlements__TimeoutSeconds=5
Platform__Entitlements__CorrelationPrefix=bplaboral
```

- `Enabled` defaults to **false**. When false, the gate denies and makes no HTTP call; existing
  behaviour is unchanged.
- When `Enabled=true`, the composition validates the base URL, app key and at least one tenant
  token source at startup; an incomplete section fails with
  `CONFIG_PLATFORM_ENTITLEMENTS_INCOMPLETE` (constant code, no values).
- A token file takes precedence for that tenant and is read on every evaluation, so the platform
  can rotate the current token without rebuilding or restarting the web process.
- The gate is registered as a scoped `IPlatformEntitlementGate`; a per-tenant singleton client pool
  preserves the SDK cache across requests for the same tenant. No concrete feature uses the gate yet;
  it is the enforcement point for a command/endpoint once the platform capability is provisioned.

Example use from an application/HTTP command:

```csharp
EntitlementDecision decision = await gate.EvaluateAsync(
    "bplaboral.sales.invoice.issue",
    CorrelationContext.Current,
    cancellationToken);
if (!decision.Allowed)
{
    // deny the command; fail-closed by default
}
```

## 4. Tests

- Unit: `tests/Bplaboral.UnitTests/Entitlements/PlatformEntitlementGateTests.cs` (12 tests):
  client fail-closed and kill-switch non-caching, kill-switch reason-only, cache scope by
  app/tenant/capability, disabled default, unresolved/reference tenant rejection, capability/app
  prefix, missing tenant token, successful evaluation with correlation header and bearer token,
  gate fail-closed non-caching, defensive kill-switch denial, token map/file rotation.
- Integration: `tests/Bplaboral.IntegrationTests/Persistence/TenantRowLevelSecurityTests.cs`
  (6 tests): every application table has `ENABLE`+`FORCE`, every table has a policy and no policy
  is unconditional `true`; a non-owner `NOBYPASSRLS` app role sees only its tenant even through
  `IgnoreQueryFilters`; cross-tenant insert raises SQLSTATE `42501` and cross-tenant update affects
  zero rows; platform-admin context sees all through the same role; anonymous sees nothing; the
  ephemeral role is not superuser, not BYPASSRLS and owns no table.
- Migration tests were updated for the new migration (37 applied) and still verify rollback,
  re-apply and idempotent deployment.
- Existing tenant-isolation and service tests run as before; their default test context was made
  explicitly platform-admin so the new RLS does not hide test fixtures.

## 5. Local verification

Executed on `feat/f1-nexolaboral-rls-and-sdk-prep` with .NET SDK 11.0.100 and a disposable
`postgres:18.6` server:

- Unit tests: 256/256 (including 12/12 in the new entitlement client/gate suite).
- Integration tests: 211/211 (including the 6 new RLS tests and 6/6 migration tests).
- Web tests: 498/498 (including the new entitlements startup-configuration test).
- TestHarness: 52/52.
- `dotnet build BPlaboral.slnx --no-restore --configuration Debug|Release -warnaserror`: 0 warnings,
  0 errors in both configurations.
- `dotnet ef migrations has-pending-model-changes --project src/Bplaboral.Infrastructure --startup-project src/Bplaboral.Infrastructure`: no pending model changes (the RLS migration is raw SQL and does not change the EF model).
- `dotnet format BPlaboral.slnx --verify-no-changes`: clean.
- Dependency audit: `dotnet list BPlaboral.slnx package --vulnerable --include-transitive` is clean
  after pinning `YamlDotNet` **18.1.2** in `Directory.Packages.props` for GHSA-r5w3-c3gf-w53h (the
  AppHost carries a direct reference to override Aspire's transitive 18.1.0; no AppHost code uses
  it).
- Secret scan, PII scan and signed table-disposition check scripts: pass.

## 6. Risks and pending work

1. **Platform-side provisioning is external.** App `bplaboral`, platform tenant, mapping with
   `external_tenant_ref` = local tenant id as text, plan, entitlement, flag and kill switch must be
   configured in the platform. This PR is ready to consume them but does not create them.
2. **Service-token issuance/rotation is an F1 bridge operation.** The app supports one token per
   local tenant and a per-tenant file read per evaluation, but the platform must mint and rotate
   the short-lived `v1.*` tokens and the operator must update the configured token/file in
   `/etc/bplaboral/bplaboral.env` or the approved secret store. A static expired token is
   fail-closed. There is no automatic secret-manager integration in this repository yet.
3. **Gate is not yet wired to a concrete feature.** The enforce point and configuration exist, but
   no current endpoint/command has a platform capability. The existing `Features:*` environment
   flags remain and are not replaced by this PR.
4. **Session settings are defence in depth, not authentication.** The app role can set the
   `app.*` GUCs if application code is compromised; the primary boundary remains the authenticated
   server-side tenant context and the non-owner role. RLS prevents cross-tenant access from a
   correctly-scoped connection, not from a fully compromised application process.
5. **Identity lookup exception.** `app_users` and `tenants` are cross-tenant readable only while the
   identity services set `app.identity_lookup`. Review code that changes authentication or e-mail
   uniqueness to keep that flag scoped to those operations.
6. **Global/operational tables without a tenant column.** ETL batch/quarantine/archive tables and
   `valuation_score_snapshots` are platform-admin-only. `valuation_score_snapshots` has no
   tenant_id; if it ever stores tenant-specific data it needs a tenant column and a tenant policy.
7. **Reference tenants 83/0/1.** They are platform-admin-only for operational data and are not
   admitted to the customer entitlements gate (the gate requires a customer tenant). The shared
   catalog rows remain visible to authenticated users under the catalog policy.
8. **No live stage evidence.** The tests use a synthetic ephemeral non-owner role and stub HTTP;
   the real stage role (`bplaboral_app`), platform token, mapping and kill-switch drill must be
   verified with the platform smoke checklist before admission.
9. **Role provisioning is manual.** The migration does not create `bplaboral_app` or its password;
   the operator must satisfy the no-superuser/no-owner/NOBYPASSRLS requirements and grants.
10. **SDK consumed as a package (vendoring removed).** The vendored copy was replaced by the
    official `NexoLaboral.Entitlements.Client` **1.0.0** package (exact version, no floating
    ranges) from GitHub Packages. Future SDK changes are consumed by bumping the pinned version
    in `Directory.Packages.props` (plus the lock files), not by re-vendoring. Local builds need a
    `read:packages` token out of band; see §2.
