# NexoLaboral platform entitlements — F1 worker gate

**Status:** implemented in the Convenciones worker for the F1 pilot. It does not enable the
worker: `Worker__Enabled=false` remains the deployed default and the platform owner still has to
provision the tenant, mapping, capability, plan, entitlement, flag, kill switch and service
token described in the platform handoff.

**Contracts:** `acamposve/nexolaboral-platform`, `docs/F1_CONVENCIONES_PR_HANDOFF.md` and
`docs/F1_CONVENCIONES_INTEGRATION_PLAN.md` at commit `c0cd888`. The platform control plane is
PostgreSQL-only and is consumed **only** over HTTPS `POST /v1/entitlements/evaluate`; this change
does not add a Supabase dependency or a direct connection to the platform database. Convenciones
keeps its existing company-scoped `company_id`/RLS model; no `tenant_id` column is added.

## What was added

| Piece | Location | Rule |
|---|---|---|
| Official .NET SDK package | `NexoLaboral.Entitlements.Client` **1.0.0** via `PackageReference` in [`Convenciones.Worker.csproj`](../../src/Convenciones.Worker/Convenciones.Worker.csproj) (version pinned in `Directory.Packages.props`) | Published from `acamposve/nexolaboral-platform` tag `sdk-v1.0.0` to GitHub Packages. Replaces the vendored copy (`EntitlementsClient.cs` @ `c0cd888`, deleted). Cache by `(app, tenant, capability)`, fail-closed, kill-switch no-cache and `X-Correlation-ID` are unchanged — the package is the same code, now under namespace `NexoLaboral.Entitlements.Client` |
| NuGet feed mapping | [`nuget.config`](../../nuget.config) | Package source mapping: only `NexoLaboral.*` resolves from `https://nuget.pkg.github.com/acamposve/index.json`; everything else keeps resolving from nuget.org. No credentials in the file |
| Options | [`PlatformEntitlementsOptions.cs`](../../src/Convenciones.Worker/Platform/PlatformEntitlementsOptions.cs) | Binds `Platform:Entitlements`; capability defaults to `convenciones.worker.process`; cache default 30 s (SDK clamp 60 s) |
| Startup policy | [`PlatformEntitlementsPolicy.cs`](../../src/Convenciones.Worker/Platform/PlatformEntitlementsPolicy.cs) | With `Worker:Enabled=true`, requires `RequireScope=true`, an explicit matching `AllowedCompanyId`/`AuthorizedCompanyId`, an http(s) `BaseUrl`, a capability and a token source; failure exits with code **7** |
| Token provider | [`PlatformServiceTokenProvider.cs`](../../src/Convenciones.Worker/Platform/PlatformServiceTokenProvider.cs) | Reads `ServiceTokenFile` on every evaluation (rotation without rebuild); otherwise returns the configured `ServiceToken`. Never logs a token |
| Gate | [`WorkerEntitlementGate.cs`](../../src/Convenciones.Worker/Platform/WorkerEntitlementGate.cs) | `PlatformWorkerGate` evaluates the capability before every `ClaimAsync`; any non-allowed decision skips the claim. `FailClosedWorkerEntitlementGate` exists for the unconfigured path |

The worker constructor now requires `IWorkerEntitlementGate`; `Program` always supplies the
platform gate. Tests supply an explicit allow/deny double, so there is no production allow-by-default
constructor.

## Behaviour

```text
Worker__Enabled=false                   -> no evaluation, no claim, container healthy
Worker__Enabled=true, scope invalid     -> startup fails closed (existing scope checks + exit 7)
Worker__Enabled=true, scope valid
    -> platform gate evaluate("convenciones.worker.process")
        -> allowed=true                 -> ClaimAsync (existing lease/deadline/company scope)
        -> source="kill_switch" or
           reason="kill_switch_active"  -> no claim; decision is never cached
        -> fail_closed (network/5xx/
           401/403/429/malformed)      -> no claim; failure is never cached
```

- The three platform kill-switch levels (global `*`, app `convenciones`, capability
  `convenciones.worker.process`) all arrive as the same denied decision; the worker does not need
  `v1/admin/*`, operator tokens or platform database access.
- `Worker__Enabled`, `Worker__DeadlineUtc`, `Worker__RequireScope`,
  `Worker__AllowedDocumentId`/`Worker__AllowedRunId`, `Worker__AllowedCompanyId` and
  `Worker__AuthorizedCompanyId` remain the local brakes. The remote gate is an additional brake.
- The gate sends a fresh `X-Correlation-ID` per evaluation (`conv-worker-<uuid>`) and logs the
  capability, `reason`, `source` and correlation id; it never logs the token, Authorization header,
  document text or client data. Repeated identical denials are log-throttled for one minute.
- The platform decision is not cached when it is a kill switch. Non-kill allowed decisions use the
  SDK cache bounded by 30 s (maximum 60 s) and scoped by `(app, tenant, capability)`.
- The F1 pilot is one company = one platform tenant. The startup policy requires the two configured
  company ids to match, and the existing `WorkerScopeValidator` still checks the company/document/run
  relationship against the database before the host starts. A job from another company is never
  claimed under the pilot token.

## Configuration

```text
Platform__Entitlements__BaseUrl=https://<platform-host>
Platform__Entitlements__WorkerCapability=convenciones.worker.process
Platform__Entitlements__ServiceToken=<v1.* token from the platform secret manager>
# or, preferred for rotation without a rebuild:
Platform__Entitlements__ServiceTokenFile=/run/secrets/nexolaboral-service-token

Worker__Enabled=false
Worker__RequireScope=true
Worker__AllowedCompanyId=<uuid of the pilot app.company>
Worker__AuthorizedCompanyId=<same uuid>
```

`deploy/.env.example` documents the keys. The deploy workflow writes the optional
`Platform__Entitlements__*` keys when the corresponding GitHub `staging` variables/secrets are
configured (`PLATFORM_ENTITLEMENTS_BASE_URL`, `PLATFORM_ENTITLEMENTS_WORKER_CAPABILITY`,
`PLATFORM_ENTITLEMENTS_SERVICE_TOKEN`, `PLATFORM_ENTITLEMENTS_SERVICE_TOKEN_FILE`). The worker
still starts disabled; the bounded `worker-enable` path remains the only activation route.

## Test evidence

- `tests/Convenciones.UnitTests/PlatformEntitlementsGateTests.cs`:
  - allowed decision + `X-Correlation-ID` propagation; body contains only the capability and no
    tenant identity;
  - kill switch (`source` and reason-only) is denied, not cached and re-allows on the next call;
  - 503 fail-closed is not cached;
  - cache is scoped by app, tenant and capability (two tenants and two apps observed);
  - token file is re-read on every call;
  - policy rejects missing scope, mismatched companies, missing endpoint/token and non-http(s) URLs,
    and accepts a valid single-company scope.
- `tests/Convenciones.IntegrationTests/ProcessingQueueTests.cs`:
  - `Worker_gate_denial_does_not_claim_or_start_processing` proves no run is claimed, no attempt row
    is created and no `processing.started` audit is written while the gate denies;
  - existing `Company_scope_never_claims_another_company` and `WorkerScopeValidatorTests` cover the
    company/document/run scope relationship; existing worker lifecycle tests run with an explicit
    allow gate.
- CI runs the full .NET build and tests (including the PostgreSQL containers) on every PR.

## Local verification

Executed on the branch `feat/f1-nexolaboral-sdk-gate` with .NET SDK 11.0.100:

- `dotnet build Convenciones.slnx --no-restore --configuration Release -warnaserror`: 0 warnings,
  0 errors.
- `dotnet test tests/Convenciones.UnitTests ...`: 264/264.
- `dotnet test tests/Convenciones.ArchitectureTests ...`: 10/10.
- `dotnet test tests/Convenciones.IntegrationTests ...`: 391/391 (PostgreSQL containers).
- `dotnet run --project tools/Convenciones.LoadTest -- self-test`: passed.
- `docker compose -f deploy/docker-compose.yml config --quiet` with the example env and dummy image
  names: valid.
- `dotnet list Convenciones.slnx package --vulnerable --include-transitive --no-restore`: no
  vulnerable packages after pinning `Microsoft.Bcl.Cryptography` **10.0.16** (GHSA-jhxf-6qff-p2jg)
  and `YamlDotNet` **18.1.2** (GHSA-r5w3-c3gf-w53h) in `Directory.Packages.props`; those packages
  arrived transitively and the pin was required for restore/audit to pass on the current date.

CI status on the PR: see the PR checks; the final run is recorded in the PR description.

## Risks and pending work

1. **Platform-side prerequisites are external.** The tenant/mapping, feature definition
   `convenciones.worker.process`, plan entitlement, tenant entitlement, flag, kill switch and
   service token belong to the platform owner. This PR is ready to consume them; it does not
   prove them in stage.
2. **Token issuance/rotation is still an F1 bridge operation.** The worker resolves the token on
   every evaluation and supports a secret file, but the platform must actually mint/rotate the
   `v1.*` token and the staging secret manager must update the configured value. A static token
   expires by design; an expired/invalid token is fail-closed (401). The handoff's secret-manager
   wiring and the stage smoke with the real platform are still pending.
3. **Stage activation requires the new configuration.** With `Worker__Enabled=true`, a missing
   `Platform:Entitlements` configuration exits with code 7 instead of processing. The owner must
   configure the platform variables/secrets before a bounded activation. The local watchdog,
   deadline and scope remain unchanged.
4. **The platform kill switch gates processing claims only.** The gate is inserted before
   `ClaimAsync`; lease recovery and the retention/financial sweepers keep their existing local
   rules (recovery only requeues, sweeps are governed by `Worker__Enabled`) and do not execute the
   processing stage. The F1 contract asks for the processing worker to stop claiming; a broader
   remote stop for every background loop would be a later decision.
5. **No multi-company pilot.** One tenant = one company; multi-company requires a platform ADR and a
   Convenciones schema/RLS change. This PR deliberately adds no `tenant_id` column.
6. **No live stage evidence yet.** The automated evidence uses stub HTTP responses and a real
   PostgreSQL queue; the real platform API, kill-switch drill and token rotation in stage remain
   pending and must be recorded with the platform smoke checklist.
7. **SDK consumed as a package (vendoring removed).** The vendored copy was replaced by the
   official `NexoLaboral.Entitlements.Client` **1.0.0** package (exact version, no floating
   ranges) from GitHub Packages. `nuget.config` maps only `NexoLaboral.*` to that feed; CI
   authenticates with `GITHUB_TOKEN` (`packages: read`) via `setup-dotnet` `source-url`. Future
   SDK changes are consumed by bumping the pinned version, not by re-vendoring.
8. **Docker builds need the token as a BuildKit secret (P7 readiness).** The image build runs
   `dotnet publish` (which restores) inside the container; it needs a `read:packages` token
   mounted as a BuildKit secret (`id=nuget_token`), never an `ARG` or `COPY` (those persist in
   layers). The Dockerfile writes a throwaway authenticated `nuget.config` from the mounted
   secret, restores with it, and deletes it in the same `RUN` — nothing lands in a layer or the
   build cache. Stage/CI: `deploy.yml` passes `GITHUB_TOKEN` as `NUGET_TOKEN`
   (`--secret id=nuget_token,env=NUGET_TOKEN`). Local build:

   ```bash
   export NUGET_TOKEN='<a PAT or token with read:packages>'
   docker build --secret id=nuget_token,env=NUGET_TOKEN --file Dockerfile --tag convenciones-api:local .
   ```

   Without the secret the build fails fast at restore with 401 against `nuget.pkg.github.com`.
