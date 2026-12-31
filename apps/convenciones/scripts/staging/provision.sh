#!/usr/bin/env bash
# Stage: provision. Creates two ephemeral staging tenants and links them to the pre-provisioned
# platform OIDC users supplied by the staging environment. The identity provider owns those users;
# this script never creates or deletes them.
set -euo pipefail
# shellcheck source=scripts/staging/lib.sh
. "$(dirname "$0")/lib.sh"

require_env CONVENCIONES_DB_HOST CONVENCIONES_DB_PORT CONVENCIONES_DB_NAME CONVENCIONES_DB_USER \
  CONVENCIONES_DB_PASSWORD CONVENCIONES_DB_SSLMODE \
  STAGING_OIDC_USER_A_EMAIL STAGING_OIDC_USER_A_SUB \
  STAGING_OIDC_USER_B_EMAIL STAGING_OIDC_USER_B_SUB \
  SSH_TARGET STAGING_API_URL

if state_exists; then
  echo "staging exercise state already exists; run the teardown stage first" >&2
  exit 2
fi

COMPANY_A="$(python3 -c 'import uuid; print(uuid.uuid4())')"
COMPANY_B="$(python3 -c 'import uuid; print(uuid.uuid4())')"
EMAIL_A="$STAGING_OIDC_USER_A_EMAIL"
EMAIL_B="$STAGING_OIDC_USER_B_EMAIL"
USER_A="$STAGING_OIDC_USER_A_SUB"
USER_B="$STAGING_OIDC_USER_B_SUB"
SUCCESS=0

cleanup() {
  if [ "$SUCCESS" = "1" ]; then
    return
  fi
  echo "provision failed; removing partial staging test data" >&2
  if [ -n "$USER_A" ]; then
    psql_run -c "delete from platform.user_role where user_id = '$USER_A';" >/dev/null 2>&1 || true
    psql_run -c "delete from platform.user_profile where user_id = '$USER_A';" >/dev/null 2>&1 || true
    psql_run -c "delete from platform.user_account where id = '$USER_A';" >/dev/null 2>&1 || true
  fi
  if [ -n "$USER_B" ]; then
    psql_run -c "delete from platform.user_role where user_id = '$USER_B';" >/dev/null 2>&1 || true
    psql_run -c "delete from platform.user_profile where user_id = '$USER_B';" >/dev/null 2>&1 || true
    psql_run -c "delete from platform.user_account where id = '$USER_B';" >/dev/null 2>&1 || true
  fi
  [ -n "$COMPANY_A" ] && psql_run -c "delete from app.company where id = '$COMPANY_A';" >/dev/null 2>&1 || true
  [ -n "$COMPANY_B" ] && psql_run -c "delete from app.company where id = '$COMPANY_B';" >/dev/null 2>&1 || true
}
trap cleanup EXIT

sed \
  -e "s/COMPANY_A_UUID/$COMPANY_A/g" \
  -e "s/COMPANY_B_UUID/$COMPANY_B/g" \
  -e "s/__USER_A_UUID__/$USER_A/g" \
  -e "s/__USER_B_UUID__/$USER_B/g" \
  -e "s/__EMAIL_A__/$EMAIL_A/g" \
  -e "s/__EMAIL_B__/$EMAIL_B/g" \
  docs/operations/staging-ai-tenants-auto.sql | psql_run

{
  printf 'COMPANY_A=%q\n' "$COMPANY_A"
  printf 'COMPANY_B=%q\n' "$COMPANY_B"
  printf 'USER_A=%q\n' "$USER_A"
  printf 'USER_B=%q\n' "$USER_B"
  printf 'EMAIL_A=%q\n' "$EMAIL_A"
  printf 'EMAIL_B=%q\n' "$EMAIL_B"
} | save_state

SUCCESS=1
{
  echo "### Staging provisioning"
  echo ""
  echo "- company A: \`$COMPANY_A\`"
  echo "- company B: \`$COMPANY_B\`"
  echo "- platform OIDC user A: \`$USER_A\`"
  echo "- platform OIDC user B: \`$USER_B\`"
  echo ""
  echo "The platform users are pre-provisioned; their credentials arrive as staging secrets and are never stored in the exercise state."
} >>"${GITHUB_STEP_SUMMARY:-/dev/null}"
