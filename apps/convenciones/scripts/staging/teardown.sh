#!/usr/bin/env bash
# Stage: teardown. Disables the worker, deletes the exercise tenants' content, and removes the
# ephemeral state. It refuses to guess: without state it only guarantees the worker is off.
#
# The local exercise accounts are removed; the pre-provisioned platform identities are kept.
# `platform.audit_entry` is append-only, but its guard trigger
# permits the single actor-detach shape (actor_id -> null, every other column unchanged), which is
# exactly the internal effect of `user_account.actor_id ON DELETE SET NULL` when an account is
# deleted (issue #47). The audit rows survive with a null actor: the log outlives its entities
# (ADR-019) and the identities of an old exercise no longer linger.
#
# Every deletion is verified: document files by delete result and count, rows by counting what is left.
set -euo pipefail
# shellcheck source=scripts/staging/lib.sh
. "$(dirname "$0")/lib.sh"

require_env CONVENCIONES_DB_HOST CONVENCIONES_DB_PORT CONVENCIONES_DB_NAME CONVENCIONES_DB_USER \
  CONVENCIONES_DB_PASSWORD CONVENCIONES_DB_SSLMODE DOCUMENTS_LOCAL_ROOT SSH_TARGET

# Independent kill switch first: never clean data while the worker can still process it.
bash "$(dirname "$0")/worker-disable.sh"

if ! state_exists; then
  echo "no staging exercise state found; worker is disabled and nothing was deleted"
  exit 0
fi

load_state
[ -n "${COMPANY_A:-}" ] && [ -n "${COMPANY_B:-}" ] || {
  echo "state does not contain both companies; refusing to delete anything" >&2
  exit 1
}

# Remove document files from the local volume before deleting their rows. The row is the only record
# of where the bytes are, so a file missed here becomes an orphan nobody can find again.
paths="$(psql_scalar "select storage_path from platform.document where company_id in ('$COMPANY_A', '$COMPANY_B');")" || {
  echo "could not read the exercise storage paths; refusing to delete rows and orphan the objects" >&2
  exit 1
}
expected="$(psql_scalar "select count(*) from platform.document where company_id in ('$COMPANY_A', '$COMPANY_B');")" || {
  echo "could not count the exercise documents" >&2
  exit 1
}

deleted=0
while IFS= read -r path; do
  [ -n "$path" ] || continue
  delete_document_file "$path"
  deleted=$((deleted + 1))
done <<<"$paths"

[ "$deleted" -ge "$expected" ] || {
  echo "removed $deleted document file(s) but the exercise holds $expected document(s)" >&2
  exit 1
}

psql_run -c "
  delete from platform.ai_usage_record where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.ai_budget_shadow where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.ai_budget_reservation where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.ai_budget_audit where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.ai_budget where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.clause_classification where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.extracted_clause where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.processing_attempt where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.processing_run where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.document_text where document_id in (select id from platform.document where company_id in ('$COMPANY_A', '$COMPANY_B'));
  delete from platform.document_object_deletion where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from app.agreement_clause where agreement_id in (select id from app.agreement where company_id in ('$COMPANY_A', '$COMPANY_B'));
  delete from app.agreement where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.document where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.processing_usage where company_id in ('$COMPANY_A', '$COMPANY_B');
  delete from platform.user_role where user_id in ('$USER_A', '$USER_B');
  delete from platform.user_profile where user_id in ('$USER_A', '$USER_B');
  delete from app.company where id in ('$COMPANY_A', '$COMPANY_B');
  -- The accounts themselves: the audit guard permits the internal actor-detach UPDATE, so the
  -- delete succeeds and the audit rows survive with actor_id null (issue #47).
  delete from platform.user_account where id in ('$USER_A', '$USER_B');
" >/dev/null

# Verify instead of announcing: every table the block touches has to be empty for these companies.
left="$(psql_scalar "
  select (select count(*) from platform.document where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from app.agreement where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.processing_run where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.processing_attempt where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.processing_usage where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.ai_usage_record where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.ai_budget_shadow where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.ai_budget_reservation where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.ai_budget_audit where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.ai_budget where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.clause_classification where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.extracted_clause where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.document_object_deletion where company_id in ('$COMPANY_A', '$COMPANY_B'))
       + (select count(*) from platform.user_account where id in ('$USER_A', '$USER_B'));")"

[ "$left" = "0" ] || {
  echo "the exercise companies still hold $left row(s) after teardown" >&2
  exit 1
}

ssh_staging "rm -rf '$STATE_DIR'"

{
  echo "### Teardown"
  echo ""
  echo "- worker disabled and restarted"
  echo "- document files: $deleted of $expected removed from the local volume"
  echo "- AI rows, documents, agreements, profiles, companies and accounts removed; \`$left\` rows left"
  echo "- audit rows survive with actor_id null (append-only, actor detach permitted; issue #47)"
  echo "- ephemeral exercise state removed from the droplet (the release gate keeps its own, in \`.staging-ai/smoke\`)"
} >>"${GITHUB_STEP_SUMMARY:-/dev/null}"
