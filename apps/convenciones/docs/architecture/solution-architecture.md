# Solution architecture — Convenciones

**Status: implemented and deployed in staging (A5, 2026-12-31).** The original proposals and
approval items remain in [decisions.md](decisions.md); the current deployed topology is in
[deployment.md](../operations/deployment.md).

Scope reference: [mvp-scope.md](mvp-scope.md). Domain detail: [domain-model.md](domain-model.md).
Contracts: [api-contracts.md](api-contracts.md). Security: [security-model.md](security-model.md).

---

## 1. Mandated constraints

| Constraint | Source | Consequence |
|---|---|---|
| .NET Aspire orchestrates local development | constitution Art. III | `AppHost` remains the orchestration target; the verified direct-run fallback is in [local-development.md](../operations/local-development.md) |
| ASP.NET Core API | Art. III | Single API process for the MVP |
| PostgreSQL on the shared platform (`platform-postgres`) | Art. III + platform integration | Npgsql provider; disposable PostgreSQL containers for tests |
| Platform OIDC + local document volume | platform integration | ASP.NET Core Identity + OpenIddict in `platform-api`; private `convenciones_documents_data` volume |
| EF Core + Npgsql data access | Art. III | No hand-written SQL layer, no second ORM |
| React + Vite + MUI | Art. III | No Tailwind, no other UI kit |
| Clean Architecture, business modules | Art. IV | Dependency direction enforced |
| No microservices | Art. IV.1 | One deployable backend |
| No CQRS / mediator / broker / generic repository by default | Phase 3 instruction | Each abstraction must be justified in §8 |

---

## 2. Architectural style

A **modular monolith**: one ASP.NET Core process, internally divided into business modules with
explicit boundaries, each module internally layered.

```mermaid
graph TB
    subgraph Browser["Browser"]
        SPA["React SPA<br/>Vite + MUI"]
    end

    subgraph Aspire["Aspire AppHost (development)"]
        API["Convenciones.Api<br/>ASP.NET Core + Minimal API"]
        WEB["Web dev server<br/>Vite"]
    end

    subgraph Platform["Platform (shared nexolaboral-stage)"]
        PG[("platform-postgres")]
        AUTH["platform-oidc<br/>(OpenIddict in platform-api)"]
        STORAGE[("convenciones_documents_data<br/>private volume")]
    end

    SPA -->|"HTTPS /api/v1"| API
    WEB -.->|"serves static bundle"| SPA
    API -->|"EF Core / Npgsql"| PG
    API -->|"JWT validation (JWKS)"| AUTH
    API -->|"document bytes"| STORAGE
    SPA -->|"Authorization Code + PKCE"| AUTH
```

The API is the only component that talks to the database. The SPA talks to the platform OIDC
provider **only** for authentication (Authorization Code + PKCE and refresh); it never talks to
`platform-postgres` or the document volume directly. Document bytes are served through the API.
Rationale in [security-model.md](security-model.md) §4.

---

## 3. Modules

The original MVP map below (six business modules and three platform modules). The implementation now
also includes the Administration, Clauses and AI modules and the shared `Convenciones.Database`
utility; the enforced project graph is in `tests/Convenciones.ArchitectureTests` and §3.4.

### 3.1 Business modules

| Module | Owns | Does not own |
|---|---|---|
| **Catalog** | `Company`, `CompanySector`, `CompanyType`, `CompanyCategory`, `EconomicActivity`, `Country`, `State`, `Municipality` | Agreement content, identity |
| **Agreements** | `CollectiveAgreement`, `AgreementClause`, `AgreementAnnex`, publication lifecycle | Comparison queries, statute text |
| **Negotiation** | `NegotiationCase`, `NegotiationParty`, `UnionPetition`, `EmployerOffer`, `NegotiationMeeting`, `MeetingAgreement` | Agreement content (it *requests* promotion from Agreements) |
| **LegalLibrary** | `Statute`, `StatuteArticle` | Agreement clauses |
| **Comparison** | `ComparisonHeadingGroup`, `ComparisonHeading`, the comparison query surface | The entities it reads (it projects them) |
| **Publishing** | `NewsArticle`, `NewsCategory`, the public read surface | Agreement content (projects it) |

### 3.2 Platform modules

| Module | Owns |
|---|---|
| **Identity** | `UserAccount`, `UserProfile`, `Role`, `Capability`, `RoleCapability`; local authorization mirror of the platform OIDC subject |
| **Documents** | `Document` metadata, private local volume (`convenciones_documents_data`), upload validation |
| **Audit** | `AuditEntry`, the interceptors that populate audit columns and write state-change entries |

### 3.3 Why Comparison and Publishing are modules rather than queries inside Agreements

Both read mainly `Agreements` data, which argues for putting them inside it. I keep them separate
because each is a **feature area with its own rules**:

- **Comparison** owns the heading taxonomy — the classification vocabulary that defines what is
  comparable. Putting the taxonomy in Agreements would bury the product's core concept in a document
  CRUD module.
- **Publishing** serves an unauthenticated audience with different latency and caching
  characteristics, and holds news, which has nothing to do with agreements.

**[A-05]** Confirm or reject this split. The alternative — fold both into `Agreements` — yields four
business modules and less ceremony, at the cost of a fatter Agreements module.

### 3.4 Dependency rules

```mermaid
graph LR
    Comparison --> Agreements
    Comparison --> LegalLibrary
    Publishing --> Agreements
    Negotiation --> Catalog
    Agreements --> Catalog
    Agreements --> Documents
    LegalLibrary --> Documents
    Negotiation --> Documents
    Publishing --> Documents

    subgraph platform["Platform (leaf)"]
        Identity
        Documents
        Audit
        Database["Convenciones.Database<br/>shared TLS parser"]
    end

    Agreements -.-> Audit
    Negotiation -.-> Audit
    LegalLibrary -.-> Audit
    Catalog -.-> Audit
    Comparison -.-> Audit
    Publishing -.-> Audit

    Identity -.-> Audit
    Documents -.-> Audit

    SharedKernel["SharedKernel<br/>(primitives only)"]
```

**Dependency rules.** The project-reference part of these rules — which project may reference which,
the module → kernel direction, and acyclicity — is enforced by `tests/Convenciones.ArchitectureTests`
(§11), which checks the real `ProjectReference` items of every source project against an explicit
permitted graph. The "read-only" clauses (2 and 3) are review rules: no test can see whether a
reference writes; that is checked in review of the query interfaces themselves.

1. A module may reference `SharedKernel`, `Identity` (for the current user), `Documents` and `Audit`.
   The composition hosts additionally reference `Convenciones.Database`, a leaf project with the one
   `DatabaseSslMode` parser shared by API, worker and migrator.
2. `Comparison` may reference `Agreements` and `LegalLibrary` **read-only via their public query
   interfaces** — it may not write their data.
3. `Publishing` may reference `Agreements` read-only, same rule.
4. `Agreements` must **not** reference `Negotiation` or `Comparison`.
5. `Negotiation` must not reference `Agreements`. Promotion is requested through an **application
   interface that Agreements implements** (`IAgreementFactory`), injected at the composition root —
   so the arrow points inward from Negotiation's point of view without a compile-time reference.
6. No cycles. `SharedKernel` contains only primitives (`Entity`, `ValueObject`, `DomainException`,
   ids, clocks) — no business logic.

---

## 4. Internal layering

Each module has three layers. Clean Architecture's dependency rule applies per module, not just
globally.

```mermaid
graph TB
    subgraph mod["Each module"]
        D["Domain<br/>entities · value objects · invariants<br/>no framework references"]
        A["Application<br/>use cases · DTOs · validation<br/>interfaces it needs from infrastructure"]
        I["Infrastructure<br/>EF Core mappings · repositories · adapters"]
        E["Endpoints<br/>Minimal API groups · result mapping"]
        E --> A
        A --> D
        I --> D
        I -.->|"implements"| A
        E --> I
    end
```

The critical compile-time guarantee is **Domain references no framework type** — no EF Core
attribute, no `DbContext`, no ASP.NET Core type, no identity-provider SDK. The current layout has no `.Domain`
project to enforce it on: each module is one project (A-06), so the boundary that the build actually
guarantees is the module graph in §3.4, enforced by `tests/Convenciones.ArchitectureTests`. The
per-layer rule becomes enforceable when a module is split into Domain and Infrastructure projects.

### 4.1 Physical layout

The tree below is the intended layout. The current solution has one project per module and no
`SharedKernel` or `Audit` project yet; `Convenciones.slnx` is authoritative for what exists.

```
src/
  Convenciones.AppHost                  # Aspire orchestration — the only run entry point
  Convenciones.ServiceDefaults          # OTel, health checks, resilience
  Convenciones.Api                      # composition root: DI, endpoint registration, auth
  Convenciones.SharedKernel             # primitives only
  modules/
    Convenciones.Catalog                 # Domain + Application
    Convenciones.Catalog.Infrastructure  # EF mappings, migrations, adapters
    Convenciones.Agreements
    Convenciones.Agreements.Infrastructure
    Convenciones.Negotiation
    Convenciones.Negotiation.Infrastructure
    Convenciones.LegalLibrary
    Convenciones.LegalLibrary.Infrastructure
    Convenciones.Comparison
    Convenciones.Comparison.Infrastructure
    Convenciones.Publishing
    Convenciones.Publishing.Infrastructure
  platform/
    Convenciones.Identity
    Convenciones.Documents
    Convenciones.Audit
  Convenciones.Web                      # React + Vite + MUI
tests/
  Convenciones.UnitTests
  Convenciones.IntegrationTests         # Testcontainers + real PostgreSQL
  Convenciones.ArchitectureTests        # dependency rules
  Convenciones.Web.Tests                # Vitest + Playwright
```

Two projects per business module rather than the canonical three (Domain / Application /
Infrastructure). **[A-06]** Reasoning: at this size a third project per module buys only a boundary
between Domain and Application — two layers that change together and are both framework-free after
the Domain/Infrastructure split. Six modules × 3 projects = 18 projects is ceremony without benefit.
Splitting Domain from Application later is a mechanical move if it ever earns its keep.

---

## 5. Data access

### 5.1 One DbContext, one schema **[A-07]**

**Decision: a single EF Core `DbContext` over one PostgreSQL schema (`public`), with module ownership
expressed as table-name prefixes and enforced by architecture tests and review.**

I considered the alternative that is more common in modular monoliths — a `DbContext` and schema per
module — and rejected it for the MVP for one concrete reason: **the product requires cross-module
atomicity.**

Promoting a negotiation to an agreement writes `MeetingAgreement` rows (Negotiation), creates a
`CollectiveAgreement` with `AgreementClause` rows (Agreements), and appends `AuditEntry` rows
(Audit). With separate contexts that is either six migrations histories plus a distributed-transaction
workaround, or a shared connection/transaction threaded through several contexts — machinery whose
cost exceeds the benefit while the boundary is still stable.

The tradeoff is honest: **module boundaries are enforced by tests and review, not by the compiler.**
Mitigation and a revisit trigger:

- `Convenciones.ArchitectureTests` enforces the project graph (§3.4): a module cannot reference
  another module's project outside the documented edges. That is a compile-time boundary, but it does
  not prove that a module avoids another module's tables through the shared `DbContext` — that remains
  a review rule.
- Every table is prefixed with its owning module (`agreements_`, `catalog_`, `negotiation_`,
  `legal_`, `comparison_`, `publishing_`, `identity_`, `documents_`, `audit_`).
- **Revisit if** two modules begin querying each other's tables directly more than once per release.
  At that point schema-per-module (and eventually an outbox) becomes justified.

### 5.2 Rules

1. **No generic repository.** EF Core's `DbContext` is already a Unit of Work and `DbSet` a
   repository. A generic wrapper would hide the capability this product actually needs: the
   comparison query is a three-way projection over clauses, headings and agreements with ordering and
   paging, not a sequence of `GetById`/`Add` calls. Repositories are used **only** for aggregates that
   genuinely need to be loaded whole (`CollectiveAgreement` with its clauses), as
   `IAgreementRepository` with intention-revealing methods.
2. **Query handlers are classes with explicit methods**, not a pipeline. Read models for comparison
   and the public portal are projected directly with `AsNoTracking()` into DTOs.
3. **No lazy loading.** It hides N+1 problems, and the legacy system's N+1 patterns are a documented
   defect to avoid.
4. **Migrations are SQL files under `supabase/migrations`, committed to Git**, one history, applied by
   `Convenciones.Migrator`. The deployment workflow applies them to `platform-postgres` after manual
   approval; CI and local tests run the same migrations against disposable PostgreSQL. The directory
   name is historical, not a Supabase dependency.
5. **PostgreSQL types are used honestly** — `date`, `timestamptz`, `boolean`, enums as constrained
   `varchar` + `CHECK` or native `enum` (see [domain-model.md](domain-model.md) §2.6), `numeric` for
   money, `text` for bodies, `jsonb` only where a schema genuinely does not exist yet.
6. **Keyset pagination for lists** that grow without bound (clauses, audit); offset pagination for
   small catalogues. Rationale and contract in [api-contracts.md](api-contracts.md) §6.

---

## 6. Frontend architecture

### 6.1 Structure

```
src/Convenciones.Web/
  src/
    app/            # composition: providers, router, theme
    shared/         # api client, auth, ui primitives, hooks
    features/
      agreements/   # list · detail · editor · clause editor
      comparison/   # workspace
      catalog/      # companies + catalogues
      negotiation/  # case workspace
      legal-library/
      publishing/   # news admin + public pages
      admin/        # users, roles, capabilities
    routes/         # route tree, guards
```

Feature folders mirror the backend modules one-for-one, so a feature lives in the same neighbourhood
on both sides. **[A-08]** Confirm the mirroring convention.

### 6.2 Technology decisions

| Concern | Choice | Why |
|---|---|---|
| Build | Vite | Mandated; no SSR requirement in MVP (see Q-14 below) |
| UI | MUI v6 + Emotion | Mandated; no Tailwind |
| Routing | React Router | Standard; no framework lock-in |
| Server state | TanStack Query | Explicit cache, retries, loading/error states per query. Justified: every screen is server-state driven; hand-rolled fetch effects would be reimplemented here anyway |
| Forms | React Hook Form + Zod | Clause and agreement forms are large and need field-level errors; Zod schemas can be shared with the API contract tests |
| Client state | React context only | There is almost no client-only state beyond the session; a store library is not justified |
| Auth | Platform OIDC Authorization Code + PKCE; tokens held in memory, PKCE transaction in sessionStorage, ID-token nonce validated | See [security-model.md](security-model.md) §3 and `src/lib/auth.ts` |

**[A-09]** TanStack Query and React Hook Form are the only two frontend dependencies beyond the
mandated set. If you want the absolute minimum, both are replaceable with hand-rolled code at a
measurable cost in review surface.

### 6.3 Screens

Detail and acceptance criteria in [mvp-scope.md](mvp-scope.md); screen-by-screen design in
[api-contracts.md](api-contracts.md) §9.

---

## 7. Asynchronous processing

The original MVP had no background jobs. The AI increment added the asynchronous clause pipeline:

- **Synchronous text extraction remains.** `POST /documents/{id}/extract` still returns `200` with the
  final extraction state.
- **Clause processing is asynchronous.** `POST /documents/{id}/process` returns `202` and writes a
  run to the PostgreSQL-backed queue; the `Convenciones.Worker` container claims it with
  `FOR UPDATE SKIP LOCKED`, calls Azure Document Intelligence and the Azure AI Foundry deployment, and
  stores clauses, attempts, usage and cost. The SPA polls the processing run.
- **No broker is introduced.** PostgreSQL is the queue; the worker is another container from the same
  API image. Worker activation is disabled by default (`Worker__Enabled=false`) and is controlled by
  the bounded staging window and the platform `convenciones.worker.process` entitlement gate.

The queue, retry/fencing, quotas, budget enforcement and provider failure model are detailed in
[AI-CLAUSE-EXTRACTION-AND-CLASSIFICATION.md](AI-CLAUSE-EXTRACTION-AND-CLASSIFICATION.md),
[AZURE-AI-CLAUSE-EXTRACTION-AND-CLASSIFICATION.md](AZURE-AI-CLAUSE-EXTRACTION-AND-CLASSIFICATION.md)
and their ADRs. Their historical Supabase references are superseded by the current deployment state
in this document and [deployment.md](../operations/deployment.md).

---

## 8. Abstraction justifications

Each abstraction the instruction warns about, with the decision and the reason:

| Abstraction | Decision | Justification |
|---|---|---|
| **CQRS** | **Required** (constitution Art. IV.4; ADR-022, Task 6) | Commands load aggregates and enforce invariants; queries project directly into read models. Applied **in code only** — one database, one `DbContext`, no separate read store. The comparison workspace is the query that earns it: a three-table projection that aggregate-loading would actively harm |
| **Mediator (MediatR)** | **Not used** | Endpoints invoke command and query handlers directly. A mediator would add a layer with exactly one handler behind it and no dispatch variability. If a cross-cutting pipeline is later needed, ASP.NET Core filters already provide it |
| **Message broker** | **Not used** | §7 — no asynchronous workload exists |
| **Generic repository** | **Not used** | §5.2.1 — EF Core is already the Unit of Work; the comparison projection needs real query capability |
| **Domain events** | **Not used in MVP** | The only cross-aggregate side effect is audit, which an EF interceptor handles uniformly. A dispatcher would add a transactional-outbox question we do not need to answer yet |
| **Unit of Work** | **Not used as an abstraction** | `DbContext.SaveChangesAsync()` in the command handler *is* the unit of work |
| **Specification pattern** | **Not used** | Filtering is per-endpoint and explicit; there is no reused composable query |
| **Result/Either type** | **Used, narrowly** | `Result<T>` for command handlers to express expected failures (not found, conflict, validation) without exceptions. Justified because the API must map failures to distinct HTTP statuses and the alternative is exception-type-to-status tables |
| **Modular monolith** | **Used** | Mandated; justified by §3 boundaries |
| **Repository (specific)** | **Used for one aggregate** | `IAgreementRepository` loads the agreement aggregate with its clauses. Justified because the invariant "publish requires ≥1 clause" spans the aggregate and must be enforced on a fully loaded instance. Query handlers never use it |

### 8.1 Command and query handlers

CQRS is applied as a **code-level split**, not as infrastructure.

| Concern | Command | Query |
|---|---|---|
| Purpose | change state | return data |
| Loads an aggregate | yes | **never** |
| Enforces domain invariants | yes | n/a |
| Writes | through the aggregate | **never** |
| Returns | `Result<T>` where `T` is an id or a small confirmation | a read model |
| EF Core | tracked entities, `SaveChangesAsync` | `AsNoTracking()`, projection to DTO |
| Location | `<Module>/Application/Commands/` | `<Module>/Application/Queries/` |
| Example | `AddClauseCommand` → `AddClauseHandler` | `GetComparisonQuery` → `GetComparisonHandler` |

A command handler never returns a read model; a query handler never touches a repository. This split
is a review convention: the architecture test enforces the project graph, not the shape of a handler
class, so the split is checked by reading the handler, not by a build failure.

**What was explicitly rejected:** a separate read database, materialised read models, event sourcing,
and any command bus. Each requires an amendment (constitution Art. XIV). None has a requirement
behind it, and full infrastructure CQRS would introduce synchronisation and eventual-consistency
problems the product does not have.

---

## 9. Observability and configuration

| Concern | Decision |
|---|---|
| Tracing / metrics | OpenTelemetry via `ServiceDefaults`; Aspire dashboard in development |
| Logging | Structured (`ILogger`), correlation id propagated from the SPA; **no** secrets or personal data in logs |
| Health checks | `/health/live`, `/health/ready` — readiness includes a database round-trip |
| Configuration | `appsettings.json` for non-secrets; **secrets only** from user-secrets locally and the deployment environment/platform secret manager (Art. VI.3) |
| Failure behaviour | Fail fast at startup if the database or required configuration is missing — never start degraded and serve errors |

## 10. Testing

| Level | Tooling | What it must cover |
|---|---|---|
| Unit | xUnit + Shouldly | Domain invariants: clause ordering, publication rules, negotiation transitions, heading exclusivity |
| Integration | xUnit + `WebApplicationFactory` + **Testcontainers PostgreSQL** | Every endpoint, every authorization rule, every validation path. Real database, real migrations |
| Architecture | xUnit (`Convenciones.ArchitectureTests`) | Permitted project references (§3.4), module → host direction, acyclic graph, namespace ownership |
| Frontend unit | Vitest + Testing Library | Form validation, comparison column rendering |
| Staging smoke | Operator smoke scripts and the release gate | The W1 spine against the deployed platform (not a substitute for integration tests) |

**No mocking of the database.** Art. VII.2 requires integration tests against real PostgreSQL; SQLite
in-memory would not exercise enums, `timestamptz`, or `numeric`.

## 11. CI and deployment

- **CI:** `.github/workflows/convenciones-ci.yml` builds and tests the .NET solution with warnings as
  errors, runs the integration suite on Testcontainers PostgreSQL, applies migrations to a fresh
  PostgreSQL 17 service, typechecks/tests/builds the web bundle, scans for secrets and validates the
  deployment worker guard. A red pipeline blocks merge (Art. VII.3); there is no Playwright job.
- **Migrations:** SQL files under `supabase/migrations`, reviewed in the PR, applied by
  `Convenciones.Migrator` to `platform-postgres` during the gated deployment. CI never touches
  staging.
- **Platform deployment:** `.github/workflows/platform-deploy.yml` is dispatched manually on `main`; it
  owns `platform-postgres`, the platform OIDC provider (`platform-api`) and the shared edge.
- **Convenciones deployment:** `.github/workflows/convenciones-deploy.yml` is dispatched manually on
  `main`; it builds/pushes images, applies migrations to `platform-postgres`, and deploys the API,
  worker and web to `/opt/convenciones` behind the platform edge.
- **Backup:** `.github/workflows/convenciones-backup.yml` covers the Convenciones database and the
  unified `convenciones_documents_data` volume in one verified set; its schedule remains disabled
  until `BACKUP_ENABLED=true`.
- **Deployment target:** the shared `nexolaboral-stage` droplet; the full topology and rollback are in
  [deployment.md](../operations/deployment.md).

## 12. Open architecture decisions requiring approval

Collected with rationale in [decisions.md](decisions.md#decisions-requiring-approval). The ones in
this document: **A-05** module split · **A-06** two projects per module · **A-07** single DbContext
and schema · **A-08** frontend feature mirroring · **A-09** two extra frontend dependencies ·
**A-10** extraction seam as a stored state. **A-11** is decided and documented in
[deployment.md](../operations/deployment.md).
