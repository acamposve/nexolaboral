# Staging AI exercise — runbook (#47 / #52)

**Status:** partially executed. Scoped worker windows processed the synthetic F-06.5 corpus (7
documents, 23 pages, $0.041, worker disabled after each run) against the deployed commit `97a2cac`. The
two-tenant isolation check and the kill-switch drill were **not** executed. Staging deploy, worker
enablement and all secrets changes need the owner's explicit approval; see
[pending owner sign-offs](owner-signoffs.md).

**Scope:** synthetic or authorized test documents only. No real collective agreement may be uploaded
until the provider terms are reviewed and approved.

## Automated stages (preferred)

A merge to `main` no longer deploys. Every stage is a separate `workflow_dispatch`; the `confirm` input
must exactly equal the stage name, and the conversation approval is still required before dispatching.

| Workflow | Stage / input | Effect |
|---|---|---|
| `Deploy staging` | `confirm=deploy` | builds images, migrates, starts the stack with **`Worker__Enabled=false`** |
| `Staging AI exercise` | `stage=provision`, `confirm=provision` | creates the two tenants, minimum role and quotas for the **pre-provisioned** platform OIDC users; no credentials are stored on the droplet |
| `Staging AI exercise` | `stage=queued-check`, `confirm=queued-check` | uploads the synthetic PDF, extracts, starts the run; asserts **Queued** with the worker off; A/B 404 checks |
| `Staging AI exercise` | `stage=isolation-check`, `confirm=isolation-check` | uses the existing identities; B uploads/extracts one synthetic document; asserts exact 201/200 and reciprocal 200/404; no run for B |
| `Staging AI exercise` | `stage=worker-enable`, `confirm=worker-enable`, `window_minutes=20` | starts the worker with an **ephemeral Compose override**, a mandatory UTC deadline and an independent watchdog; the main `.env` stays false |
| `Staging AI exercise` | `stage=completed-check`, `confirm=completed-check` | waits for `Completed`, reads clauses, repeats A/B 404 checks |
| `Staging AI exercise` | `stage=worker-disable`, `confirm=worker-disable` | stops the watchdog, removes the override, recreates the worker from the main compose and verifies env, restart policy and health |
| `Staging AI exercise` | `stage=teardown`, `confirm=teardown` | disables the worker, deletes only this exercise's document files/local accounts/tenants, removes state |

Commands (only after the explicit window approval; do not chain them):

```bash
gh workflow run convenciones-deploy.yml --ref main -f confirm=deploy
gh workflow run convenciones-staging-exercise.yml --ref main -f stage=provision -f confirm=provision
gh workflow run convenciones-staging-exercise.yml --ref main -f stage=queued-check -f confirm=queued-check
gh workflow run convenciones-staging-exercise.yml --ref main -f stage=isolation-check -f confirm=isolation-check
gh workflow run convenciones-staging-exercise.yml --ref main -f stage=worker-enable -f confirm=worker-enable -f window_minutes=20 \
  -f allowed_company_id="$AUTHORIZED_COMPANY_ID" -f allowed_document_id="$DOC_A" -f allowed_run_id="$RUN_A"
gh workflow run convenciones-staging-exercise.yml --ref main -f stage=completed-check -f confirm=completed-check
gh workflow run convenciones-staging-exercise.yml --ref main -f stage=worker-disable -f confirm=worker-disable
gh workflow run convenciones-staging-exercise.yml --ref main -f stage=teardown -f confirm=teardown
```

The IDs must identify an existing authorized company, its document and that document's run.
`AUTHORIZED_COMPANY_ID` must match the independently configured staging variable
`STAGING_AUTHORIZED_COMPANY_ID`; it is not an authorization source by itself. The manual sections
below are diagnostic references, not an alternative worker activation procedure.

## 0. What the operator must provide

| Value | Where to get it | Where it goes |
|---|---|---|
| Foundry endpoint | Azure Portal → resource **ai-convenciones-hxetrj** → *Keys and Endpoint* → Endpoint (expected `https://ai-convenciones-hxetrj.cognitiveservices.azure.com/`) | GitHub **variable** `AZURE_AI_ENDPOINT` (environment `staging`) |
| Foundry API key | same page → *KEY 1* | GitHub **secret** `AZURE_AI_API_KEY` (environment `staging`) |
| Deployment name | Foundry portal → **ai-convenciones-hxetrj** → *Models + endpoints* → deployment `clauses-mistral` | GitHub **variable** `AZURE_AI_DEPLOYMENT` |
| Document Intelligence endpoint | Azure Portal → resource **di-convenciones-hxetrj** → *Keys and Endpoint* (expected `https://di-convenciones-hxetrj.cognitiveservices.azure.com/`) | GitHub **variable** `DOCUMENT_INTELLIGENCE_ENDPOINT` |
| Document Intelligence key | same page → *KEY 1* | GitHub **secret** `DOCUMENT_INTELLIGENCE_API_KEY` |
| Platform OIDC client id | Platform owner; register a public SPA client with redirect URI `<public-base>/auth/callback` | GitHub **variable** `CONVENCIONES_OIDC_CLIENT_ID` (environment `staging`) |
| Platform OIDC redirect URI | Exact registered URI, e.g. `https://<public-base>/auth/callback` | GitHub **variable** `CONVENCIONES_OIDC_REDIRECT_URI` |
| Convenciones database | PostgreSQL role/database on the platform cluster or a dedicated container | `CONVENCIONES_DB_HOST`, `CONVENCIONES_DB_PORT`, `CONVENCIONES_DB_NAME`, `CONVENCIONES_DB_USER`, `CONVENCIONES_DB_SSLMODE` (variables) and `CONVENCIONES_DB_PASSWORD` (secret) |
| Platform OIDC user A/B | `POST /v1/admin/users` (operator token with `platform.admin`) or the Convenciones invitation endpoint | variables `STAGING_OIDC_USER_A_EMAIL`, `STAGING_OIDC_USER_A_SUB`, `STAGING_OIDC_USER_B_EMAIL`, `STAGING_OIDC_USER_B_SUB`; secrets `STAGING_OIDC_USER_A_PASSWORD`, `STAGING_OIDC_USER_B_PASSWORD` |
| Platform identity admin operator secret | Platform owner; same high-privilege `op1.*` operator signing secret as the platform admin API | GitHub **secret** `PLATFORM_IDENTITY_ADMIN_OPERATOR_SECRET` (environment `staging`), consumed by the API as `Platform__IdentityAdmin__OperatorSecret` |
| NexoLaboral platform base URL | Platform owner (F1 handoff) | GitHub **variable** `PLATFORM_ENTITLEMENTS_BASE_URL` (environment `staging`) |
| NexoLaboral worker capability | Platform handoff; default `convenciones.worker.process` | GitHub **variable** `PLATFORM_ENTITLEMENTS_WORKER_CAPABILITY` (optional) |
| NexoLaboral service token | Platform owner / secret manager (`v1.*` for `convenciones` + pilot tenant) | GitHub **secret** `PLATFORM_ENTITLEMENTS_SERVICE_TOKEN` or **variable** `PLATFORM_ENTITLEMENTS_SERVICE_TOKEN_FILE` for a mounted rotating file |

The worker resolves the token on every evaluation and fails closed if the platform or the token is
unavailable. See [platform-entitlements.md](platform-entitlements.md).

Never paste a key into a commit, issue, log, chat or `.env.example`. The workflow writes the real
`.env` on the droplet with `umask 077`; the file must stay `chmod 600`.

## 1. Configure GitHub `staging`

Do this from a trusted machine, in the repository, with `gh` authenticated. The commands read the
value interactively so it does not end up in shell history or terminal output.

```bash
gh variable set AZURE_AI_ENDPOINT --env staging --repo acamposve/convencion-aspire-ai
# paste https://ai-convenciones-hxetrj.cognitiveservices.azure.com/

gh variable set AZURE_AI_DEPLOYMENT --env staging --repo acamposve/convencion-aspire-ai
# paste clauses-mistral

gh secret set AZURE_AI_API_KEY --env staging --repo acamposve/convencion-aspire-ai
# paste KEY 1; the prompt does not echo it

gh variable set DOCUMENT_INTELLIGENCE_ENDPOINT --env staging --repo acamposve/convencion-aspire-ai
# paste https://di-convenciones-hxetrj.cognitiveservices.azure.com/

gh secret set DOCUMENT_INTELLIGENCE_API_KEY --env staging --repo acamposve/convencion-aspire-ai
# paste the DI key
```

Verify names only (values are intentionally not printed):

```bash
gh variable list --env staging --repo acamposve/convencion-aspire-ai
gh secret list  --env staging --repo acamposve/convencion-aspire-ai
```

The deploy workflow writes `Worker__Enabled=false` on every deploy. Activate only through the scoped,
time-bounded workflow (§5); do not edit the main `.env` to enable the worker.

## 2. Verify the platform OIDC client and local document volume

1. Confirm the platform OIDC public SPA client exists and allows the exact
   `<public-base>/auth/callback` redirect URI, plus the post-logout URI `<public-base>/login`.
2. Confirm the platform users named by `STAGING_OIDC_USER_A_*` and `STAGING_OIDC_USER_B_*` exist.
   Provision them with `POST /v1/admin/users` (operator token with `platform.admin`) or with the
   Convenciones invitation endpoint, and capture their `sub` values before the exercise.
3. Confirm the Convenciones stack has the `convenciones_documents_data` volume mounted at
   `/var/lib/convenciones/documents` in both API and worker. The directory is private to the
   containers; the browser never receives a storage key that it can fetch directly.

## 3. Deploy the configuration PR (after approval)

1. Merge the configuration PR; CI must be green. **The merge does not deploy.**
2. Dispatch the deployment manually, only after the owner's explicit window approval:

```bash
gh workflow run convenciones-deploy.yml --ref main -f confirm=deploy
```

3. Confirm the workflow emitted no “Azure AI settings are incomplete” warning; if it did, a variable or
   secret name is missing — fix it before proceeding.
4. Confirm the API is healthy:

```bash
curl -fsS "$CONVENCIONES_PUBLIC_BASE_URL/api/health/ready"
```

4. Confirm the worker is **disabled**:

```bash
ssh <SSH_USER>@138.197.15.40
cd /opt/convenciones
docker compose logs --tail=50 worker | grep -E "disabled|stage_not_configured|Worker"
```

Expected: `Worker is disabled (Worker:Enabled=false); the container stays healthy.`
Do not print the contents of `.env`.

## 4. Create the two staging tenants

### 4.1 Use the pre-provisioned platform users

Platform OIDC users are managed by the platform; Convenciones does not create, invite or delete them.
Create two platform users through the platform's provisioning path, capture each `sub`, email and
credential, and configure:

- variables `STAGING_OIDC_USER_A_EMAIL`, `STAGING_OIDC_USER_A_SUB`,
  `STAGING_OIDC_USER_B_EMAIL`, `STAGING_OIDC_USER_B_SUB`;
- secrets `STAGING_OIDC_USER_A_PASSWORD`, `STAGING_OIDC_USER_B_PASSWORD`.

The `provision` stage creates the local Convenciones accounts with those subjects. It never stores or
prints the passwords.

### 4.2 Run the tenant SQL

Open [`staging-ai-tenants.sql`](staging-ai-tenants.sql), replace:

- `USER_A_UUID` with `STAGING_OIDC_USER_A_SUB`
- `USER_B_UUID` with `STAGING_OIDC_USER_B_SUB`

Run it against the Convenciones database (for example through the database container). The script creates two companies, their profiles, the `editor`
dedicated `ai_staging_tester` role (document read/write + clause read/process/review only) and the staging quota (5 documents / 100 pages / 500,000
tokens). It is safe to re-run: inserts are idempotent.

Expected output: two rows with the company ids and names.

## 5. Enable the worker for the exercise window

Use the `worker-enable` workflow command above only after explicit approval and with the authorized
company and existing document/run IDs. The workflow and startup validator enforce the staging
allowlist, tenant relationships, scope and deadline; an invalid scope must fail closed. For an
immediate stop, dispatch `worker-disable` as shown above and verify its result. Do not enable the
worker by editing `.env` or running the default Compose service directly.

## 6. Exercise the happy path (tenant A)

The API base is `${CONVENCIONES_PUBLIC_BASE_URL}/api`. Staging is HTTPS; only synthetic/authorized
documents are allowed.

```bash
export API="${CONVENCIONES_PUBLIC_BASE_URL}/api"
export STAGING_OIDC_AUTHORITY=https://209-38-70-87.sslip.io
export STAGING_OIDC_CLIENT_ID=...
export STAGING_OIDC_REDIRECT_URI=...
export SSH_TARGET=...

# Reuses the same Authorization Code + PKCE login helper as the automated exercise.
. scripts/staging/lib.sh
TOKEN_A="$(api_token "$STAGING_OIDC_USER_A_EMAIL" "$STAGING_OIDC_USER_A_PASSWORD")"
```

Upload a **synthetic or explicitly authorized** PDF:

```bash
curl -fsS -X POST "$API/documents" \
  -H "Authorization: Bearer $TOKEN_A" \
  -F "file=@/path/to/synthetic-contract.pdf;type=application/pdf"
```

Take the returned document id and extract the text, then start processing:

```bash
curl -fsS -X POST "$API/documents/$DOC_A/extract" -H "Authorization: Bearer $TOKEN_A"
curl -fsS -X POST "$API/documents/$DOC_A/process" -H "Authorization: Bearer $TOKEN_A"
```

Poll the run until `Completed` (or a documented error):

```bash
curl -fsS "$API/documents/$DOC_A/processing" -H "Authorization: Bearer $TOKEN_A" | jq
curl -fsS "$API/documents/$DOC_A/clauses?page=1&pageSize=25" -H "Authorization: Bearer $TOKEN_A" | jq
```

Record: run id, status, clause count, classified/unclassified counts, quota usage.

## 7. Cross-tenant denial (tenant B)

Get `TOKEN_B` the same way. Every response for A's resources must be **404**, not 403 and not 200:

```bash
for path in \
  "documents/$DOC_A" \
  "documents/$DOC_A/text" \
  "documents/$DOC_A/clauses" \
  "documents/$DOC_A/processing" \
  "processing/$RUN_A" \
  "clauses/$CLAUSE_A"; do
  code=$(curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $TOKEN_B" "$API/$path")
  echo "$code  $path"
done
```

Expected: `404` on every line. Also confirm B's own document list does not contain A's id:

```bash
curl -fsS "$API/documents" -H "Authorization: Bearer $TOKEN_B" | jq '.items[].id'
```

Record the exact status codes and timestamps in the results document.

## 8. Quota check

Tenant A has 5 documents / 100 pages / 500,000 tokens. Start a sixth run and confirm:

```bash
curl -s -o /tmp/quota.json -w '%{http_code}\n' -X POST \
  "$API/documents/$DOC_SIXTH/process" -H "Authorization: Bearer $TOKEN_A"
cat /tmp/quota.json | jq
```

Expected: `409` with `code = "quota_exceeded"` (or `concurrency_limit` if another run is active). Never
delete quota/usage rows to make the test pass; record the response.

## 9. Kill-switch drill

1. While the worker is **disabled**, upload/process a fresh synthetic document with A.
2. Confirm the run stays `Queued` after 30–60 seconds:

```bash
curl -fsS "$API/documents/$DOC_KILL/processing" -H "Authorization: Bearer $TOKEN_A" | jq '.status,.stage'
```

3. Enable the worker (§5) and wait for `Completed`; confirm clauses exist.
4. Disable the worker again (§5). Verify the worker logs show the disabled message and no new claims.

Record timestamps for disable → queued, enable → completed, and the final disabled state.

## 10. Evidence and closure

Write `docs/operations/staging-ai-exercise-results.md` with:

- date, commit deployed and image tag;
- the exact status codes from §7;
- run ids, clause counts, quota responses;
- kill-switch timestamps and final status;
- screenshots or log excerpts with **no secrets and no contract text**;
- open issues and whether #47 criteria are met.

#47 can be closed only when every acceptance check has evidence. #52 starts after that closure.

## 11. Stop conditions

Abort the exercise and disable the worker immediately if:

- any cross-tenant request returns 200 or non-404;
- a secret appears in a log, response or commit;
- the document volume is not private to the API/worker;
- the worker logs a provider error that mentions an unexpected endpoint or key;
- the document is not synthetic/authorized.

After the exercise the worker **must** remain `Worker__Enabled=false`.

## 12. What the teardown removes, and what survives on purpose

Run it as `stage=teardown` + `confirm=teardown` (workflow **Staging AI exercise**). Verified on staging on
2026-11-29 (run [46258349088](https://github.com/acamposve/convencion-aspire-ai/actions/runs/46258349088)),
which closed #133.

### Removed

- Every document file of both exercise companies, removed from the local volume and counted against
  the document count.
- In one transaction: `ai_usage_record`, `ai_budget`, `ai_budget_shadow`, `ai_budget_reservation`,
  `ai_budget_audit`, `clause_classification`, `extracted_clause`, `processing_attempt`, `processing_run`,
  `document_text`, `document_object_deletion`, `agreement_clause`, `agreement`, `document`,
  `processing_usage`, `user_role`, `user_profile`.
- Both `app.company` rows, which cascades `platform.company_quota`.
- The exercise's own state directory `/opt/convenciones/.staging-ai/exercise` on the droplet. The release
  gate keeps its state in `.staging-ai/smoke` and the worker kill switch and watchdog keep their files in
  `.staging-ai` itself, so this `rm -rf` only removes the exercise's state.

Counts read back after that run, for the two exercise companies: companies 0, documents 0, runs 0, attempts
0, extracted clauses 0, document text 0, quotas 0. The two prefixes those companies had in the document
volume are gone and only `Empresa Demo`'s remains. `Empresa Demo`'s four documents were not touched, which is
correct: this stage only knows the companies in its own state file, and classifying that tenant is #140.

### Survives on purpose

| What | State after the run | Why it stays |
|---|---|---|
| `platform.audit_entry` | the exercise's audit rows remain, with `actor_id` null where they named a removed account | the table is append-only, by design and by constitution; the guard trigger permits only the actor-detach shape (issue #47) |
| Platform OIDC identities | the two pre-provisioned users remain in the platform | identities are platform-owned and reused; they are provisioned by `POST /v1/admin/users` or the invitation endpoint, not by the exercise |

The local exercise accounts are now removed with the rest of the tenant (issue #47): the audit guard
permits exactly the internal `actor_id -> null` update that `user_account.actor_id ON DELETE SET NULL`
fires, so the delete succeeds while the audit content stays immutable. The pre-provisioned platform
OIDC identities survive the exercise and are reused by the next run.

### What those 22 documents were

Before this run the two exercise tenants held 22 documents (A 21, B 1). Fifteen were byte-for-byte identical
to files tracked in this repository:

| File | SHA-256 (first 12) | Bytes | Rows on staging |
|---|---|---|---|
| `tests/fixtures/synthetic-contract.pdf` | `4b3d6e1943db` | 1,002 | 6 in tenant A, 1 in tenant B |
| `docs/quality/corpus/pdf/synthetic-d01-labour-construction.pdf` | `7ca47db1fb9f` | 63,656 | 1 |
| `docs/quality/corpus/pdf/synthetic-d02-commercial-supply.pdf` | `2b68906bb638` | 63,568 | 1 |
| `docs/quality/corpus/pdf/synthetic-d03-nda.pdf` | `cae16de69872` | 58,252 | 1 |
| `docs/quality/corpus/pdf/synthetic-d04-service-sla.pdf` | `27f9e9875f9a` | 61,273 | 2 (`synthetic-d04-service-sla.pdf` and `d04-v2.pdf`, the same bytes twice) |
| `docs/quality/corpus/pdf/synthetic-d05-ip-licence.pdf` | `dd1048b0e8ab` | 62,789 | 1 |
| `docs/quality/corpus/pdf/synthetic-d06-irregular-formatting.pdf` | `60a6317918c8` | 61,294 | 1 |
| `docs/quality/corpus/pdf/synthetic-d07-unclassifiable.pdf` | `10960d5294b9` | 60,150 | 1 |

The remaining seven, uploaded on 2026-11-15 at 15:22, were an earlier revision of the same synthetic corpus
(`synthetic-d01…d07`; 62,654 / 62,567 / 57,487 / 60,520 / 62,008 / 60,725 / 59,570 bytes) with no counterpart
in the repository. They are synthetic by name and provenance, but not provable by hash, and the
[triage rule](staging-document-triage.md) keeps only what is provably synthetic or officially public — so
they were purged with the rest. Nothing referenced anywhere was lost: the corpus that matters is the one in
`docs/quality/corpus/pdf/`.

### Verifying afterwards

```sql
-- Only the tenants that are meant to be there
select c.name, count(d.id) as documents
from app.company c left join platform.document d on d.company_id = c.id
group by c.name order by c.name;

-- What survives by design
select (select count(*) from platform.user_account) as accounts,
       (select count(*) from platform.audit_entry)  as audit_rows;
```

A published agreement from a stale exercise would still be visible in the public portal, which is why the
exercise never publishes anything (#47 owns that flow).
